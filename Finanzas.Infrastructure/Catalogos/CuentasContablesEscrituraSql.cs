using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Catalogos;

internal sealed partial class CuentasContablesSql
{
    private const string UbicacionInvalida = "La ubicación seleccionada no existe o se encuentra inactiva.";
    private const string CuentaDuplicada = "Ya existe una nomenclatura con ese número de cuenta para la ubicación seleccionada.";

    public async Task<CuentaContableItem?> GuardarAsync(int? id, CuentaContableCambio cambio, ContextoOperacion actor, CancellationToken ct)
    {
        var ubicacion = (await ObtenerUbicacionesAsync(cambio.IdUbicacion, ct)).SingleOrDefault(x => x.Estado == 1);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BloquearEscriturasAsync(conexion, tx, ct);
        var anterior = id.HasValue ? await LeerCuentaAsync(conexion, tx, id.Value, ct) : null;
        if (id.HasValue && anterior is null) return null;
        if (ubicacion is null) throw new InvalidOperationException(UbicacionInvalida);
        var numero = cambio.NumeroCuenta?.Trim() ?? string.Empty;
        var descripcion = cambio.DescripcionCuenta?.Trim() ?? string.Empty;
        if (ValidarCampos(numero, descripcion) is { } error) throw new InvalidOperationException(error);
        var existe = await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit, CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.CuentaContable WHERE idUbicacion=@Ubicacion AND numeroCuenta=@Numero
                AND (@Id IS NULL OR idCuentaContable<>@Id)
            ) THEN 1 ELSE 0 END);
            """, new { Ubicacion = ubicacion.IdUbicacion, Numero = numero, Id = id }, tx, cancellationToken: ct));
        if (existe) throw new InvalidOperationException(CuentaDuplicada);

        var ids = cambio.IdsDescripcionLiquidacion?.Distinct().ToArray() ?? [];
        var tipos = await LeerTiposActivosAsync(conexion, tx, ids, ct);
        if (ValidarTipos(ubicacion, cambio.IdUnidadOrganizacional, ids, tipos, esImportacion: false) is { } errorTipos)
            throw new InvalidOperationException(errorTipos);

        Cuenta cuenta;
        try
        {
            cuenta = await AplicarAsync(conexion, tx, anterior, ubicacion, numero, descripcion, actor.UsuarioId, ct);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException(CuentaDuplicada, ex);
        }
        await SincronizarTiposAsync(conexion, tx, cuenta.IdCuentaContable, cambio.IdUnidadOrganizacional, ids, ct);
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "FINANZAS", "CUENTA_CONTABLE",
            cuenta.IdCuentaContable.ToString(CultureInfo.InvariantCulture), anterior is null ? "CREAR" : "ACTUALIZAR",
            anterior is null ? "Cuenta contable creada." : "Cuenta contable actualizada.", cuenta, ct, anterior,
            detalle: new { cambio.IdUnidadOrganizacional, cambio.IdsDescripcionLiquidacion });
        var resultado = await LeerDetalleAsync(conexion, tx, cuenta, ubicacion, ct);
        await tx.CommitAsync(ct);
        return resultado;
    }

    public async Task<CuentaContableItem?> CambiarEstadoAsync(int id, int estado, ContextoOperacion actor, CancellationToken ct)
    {
        var ubicaciones = await ObtenerUbicacionesAsync(null, ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BloquearEscriturasAsync(conexion, tx, ct);
        var anterior = await LeerCuentaAsync(conexion, tx, id, ct);
        if (anterior is null) return null;
        var cuenta = anterior with { Estado = estado == 1 };
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.CuentaContable SET estado=@Estado, modificadoPor=@UsuarioId, fechaModificado=SYSUTCDATETIME()
            WHERE idCuentaContable=@Id;
            """, new { Id = id, cuenta.Estado, actor.UsuarioId }, tx, cancellationToken: ct));
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "FINANZAS", "CUENTA_CONTABLE",
            id.ToString(CultureInfo.InvariantCulture), cuenta.Estado ? "ACTIVAR" : "DESACTIVAR",
            cuenta.Estado ? "Cuenta contable activada." : "Cuenta contable desactivada.", cuenta, ct, anterior);

        var ubicacion = ubicaciones.SingleOrDefault(x => x.IdUbicacion == cuenta.IdUbicacion);
        var resultado = ubicacion is null ? null : await LeerDetalleAsync(conexion, tx, cuenta, ubicacion, ct);
        await tx.CommitAsync(ct);
        return resultado;
    }

    public async Task<CuentaContableImportacion> ImportarAsync(IReadOnlyList<CuentaContableFilaImportacion>? filas,
        ContextoOperacion actor, CancellationToken ct)
    {
        if (filas is not { Count: > 0 }) throw new InvalidOperationException("Debes incluir al menos una fila para importar.");
        if (filas.Count > 500) throw new InvalidOperationException("La importación admite un máximo de 500 filas por archivo.");
        var ordenadas = filas.OrderBy(x => x.NumeroFila).ToArray();
        var ubicaciones = (await ObtenerUbicacionesAsync(null, ct)).Where(x => x.Estado == 1).ToDictionary(x => x.IdUbicacion);
        var ids = ordenadas.Where(x => x.SincronizarTiposGasto).SelectMany(x => x.IdsDescripcionLiquidacion ?? []).Distinct().ToArray();

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await BloquearEscriturasAsync(conexion, tx, ct);
        var tipos = await LeerTiposActivosAsync(conexion, tx, ids, ct);
        var validacion = ValidarImportacion(ordenadas, ubicaciones, tipos);
        if (validacion.Count > 0) return new(0, 0, validacion.Count, validacion);

        var resultados = new List<CuentaContableFilaImportada>(ordenadas.Length);
        var filaActual = 0;
        int creadas;
        int actualizadas;
        try
        {
            foreach (var fila in ordenadas)
            {
                filaActual = fila.NumeroFila;
                var numero = fila.NumeroCuenta.Trim();
                var anterior = await conexion.QuerySingleOrDefaultAsync<Cuenta>(new CommandDefinition($"""
                    SELECT {Columnas} FROM finanzas.CuentaContable c WHERE idUbicacion=@IdUbicacion AND numeroCuenta=@Numero;
                    """, new { fila.IdUbicacion, Numero = numero }, tx, cancellationToken: ct));
                var cuenta = await AplicarAsync(conexion, tx, anterior, ubicaciones[fila.IdUbicacion], numero,
                    fila.DescripcionCuenta.Trim(), actor.UsuarioId, ct);
                if (fila.SincronizarTiposGasto)
                    await SincronizarTiposAsync(conexion, tx, cuenta.IdCuentaContable, fila.IdUnidadOrganizacional, fila.IdsDescripcionLiquidacion ?? [], ct);
                resultados.Add(new(fila.NumeroFila, anterior is null ? "CREADA" : "ACTUALIZADA", null));
            }

            creadas = resultados.Count(x => x.Accion == "CREADA");
            actualizadas = ordenadas.Length - creadas;
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "FINANZAS", "CUENTA_CONTABLE", "IMPORTACION", "IMPORTAR",
                "Importación masiva de cuentas contables completada.", null, ct, detalle: new
                {
                    TotalFilas = ordenadas.Length,
                    Creadas = creadas,
                    Actualizadas = actualizadas,
                    TiposGastoSincronizados = ordenadas.Count(x => x.SincronizarTiposGasto)
                });
        }
        catch (SqlException error) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("La importación de cuentas contables falló en la fila {Fila} con error SQL {Numero}.", filaActual, error.Number);
            // La transacción se revierte al salir. El detalle técnico queda en el registro del servicio.
            var errores = ordenadas.Select(x => new CuentaContableFilaImportada(x.NumeroFila, "ERROR", x.NumeroFila == filaActual
                ? "No fue posible guardar esta fila. La importación se revirtió."
                : "No se aplicó porque la importación se revirtió al fallar otra fila.")).ToArray();
            return new(0, 0, errores.Length, errores);
        }
        await tx.CommitAsync(ct);
        return new(creadas, actualizadas, 0, resultados);
    }

    private static IReadOnlyList<CuentaContableFilaImportada> ValidarImportacion(CuentaContableFilaImportacion[] filas,
        IReadOnlyDictionary<int, Ubicacion> ubicaciones, IReadOnlyDictionary<int, TipoGasto> tipos)
    {
        var errores = new List<CuentaContableFilaImportada>();
        var clavesCuenta = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var vinculaciones = new HashSet<(int Unidad, int Tipo)>();
        foreach (var fila in filas)
        {
            var numero = fila.NumeroCuenta?.Trim() ?? string.Empty;
            var descripcion = fila.DescripcionCuenta?.Trim() ?? string.Empty;
            var ids = fila.SincronizarTiposGasto ? fila.IdsDescripcionLiquidacion ?? [] : [];
            if (!ubicaciones.TryGetValue(fila.IdUbicacion, out var ubicacion))
                errores.Add(new(fila.NumeroFila, "ERROR", UbicacionInvalida));
            else if (ValidarCampos(numero, descripcion) is { } error)
                errores.Add(new(fila.NumeroFila, "ERROR", error));
            else if (!clavesCuenta.Add($"{fila.IdUbicacion}|{numero}"))
                errores.Add(new(fila.NumeroFila, "ERROR", "La combinación ubicación y número de cuenta está repetida en el archivo."));
            else if (ValidarTipos(ubicacion, fila.IdUnidadOrganizacional, ids, tipos, esImportacion: true) is { } errorTipos)
                errores.Add(new(fila.NumeroFila, "ERROR", errorTipos));
            else if (fila.IdUnidadOrganizacional is int unidad)
            {
                var repetidos = false;
                foreach (var id in ids) repetidos |= !vinculaciones.Add((unidad, id));
                if (repetidos) errores.Add(new(fila.NumeroFila, "ERROR", "El mismo tipo de gasto y unidad organizacional aparece más de una vez."));
            }
        }
        return errores;
    }

    private static string? ValidarCampos(string numero, string descripcion) =>
        numero.Length == 0 || descripcion.Length == 0 ? "Número y descripción de cuenta son obligatorios."
        : numero.Length > 50 ? "El número de cuenta admite un máximo de 50 caracteres."
        : descripcion.Length > 255 ? "La descripción admite un máximo de 255 caracteres."
        : null;

    private static string? ValidarTipos(Ubicacion ubicacion, int? unidad, IReadOnlyList<int> ids,
        IReadOnlyDictionary<int, TipoGasto> tipos, bool esImportacion)
    {
        if (ids.Count == 0) return null;
        if (unidad is null or <= 0) return "Debes seleccionar el área organizacional para vincular tipos de gasto.";
        if (esImportacion && ids.Any(id => !tipos.ContainsKey(id))) return "Uno o más tipos de gasto no existen o están inactivos.";
        var destino = Destino(ubicacion.IdTipoUbicacion);
        if (destino == "RESTAURANTE") return "Las cuentas de Restaurante no admiten tipos de gasto vinculados.";
        var codigo = $"VIATICO_{destino}";
        return ids.Any(id => !tipos.TryGetValue(id, out var tipo) || (!esImportacion && !tipo.TipoActivo) ||
            !string.Equals(tipo.Codigo, codigo, StringComparison.OrdinalIgnoreCase))
            ? $"Solo puedes vincular tipos de gasto correspondientes a {destino.ToLowerInvariant()}." : null;
    }

    private static async Task<IReadOnlyDictionary<int, TipoGasto>> LeerTiposActivosAsync(DbConnection conexion,
        DbTransaction tx, int[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return new Dictionary<int, TipoGasto>();
        var tipos = await conexion.QueryAsync<TipoGasto>(new CommandDefinition("""
            SELECT d.idDescripcionLiquidacion,t.codigo,CONVERT(bit,t.estado) AS tipoActivo
            FROM finanzas.DescripcionLiquidacion d JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=d.idTipoLiquidacion
            JOIN OPENJSON(@Ids) WITH (id int '$') i ON i.id=d.idDescripcionLiquidacion
            WHERE d.estado=1;
            """, new { Ids = JsonSerializer.Serialize(ids) }, tx, cancellationToken: ct));
        return tipos.ToDictionary(x => x.IdDescripcionLiquidacion);
    }

    private static async Task BloquearEscriturasAsync(DbConnection conexion, DbTransaction tx, CancellationToken ct)
    {
        // Los pares gasto y unidad pueden transferirse entre cuentas durante una importación.
        var resultado = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @resultado int;
            EXEC @resultado=sys.sp_getapplock @Resource='finanzas.CuentaContable', @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=10000;
            SELECT @resultado;
            """, transaction: tx, cancellationToken: ct));
        if (resultado < 0) throw new InvalidOperationException("Las cuentas contables se están modificando. Vuelve a intentar.");
    }

    private static async Task<Cuenta> AplicarAsync(DbConnection conexion, DbTransaction tx, Cuenta? anterior, Ubicacion ubicacion,
        string numero, string descripcion, int? usuarioId, CancellationToken ct)
    {
        var tipo = ubicacion.IdTipoUbicacion == 1 ? "CAJA_CHICA" : Destino(ubicacion.IdTipoUbicacion);
        var valores = new { Id = anterior?.IdCuentaContable, ubicacion.IdUbicacion, Numero = numero, Descripcion = descripcion, Tipo = tipo, UsuarioId = usuarioId };
        if (anterior is null)
        {
            var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT finanzas.CuentaContable (idUbicacion,numeroCuenta,descripcionCuenta,tipo,estado,creadoPor,fechaCreado)
                VALUES (@IdUbicacion,@Numero,@Descripcion,@Tipo,1,COALESCE(@UsuarioId,1),SYSUTCDATETIME());
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """, valores, tx, cancellationToken: ct));
            return new(id, ubicacion.IdUbicacion, numero, descripcion, tipo, true);
        }
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.CuentaContable SET idUbicacion=@IdUbicacion,numeroCuenta=@Numero,descripcionCuenta=@Descripcion,
                tipo=@Tipo,modificadoPor=@UsuarioId,fechaModificado=SYSUTCDATETIME() WHERE idCuentaContable=@Id;
            """, valores, tx, cancellationToken: ct));
        return new(anterior.IdCuentaContable, ubicacion.IdUbicacion, numero, descripcion, tipo, anterior.Estado);
    }

    private static Task SincronizarTiposAsync(DbConnection conexion, DbTransaction tx, int idCuenta,
        int? unidad, IReadOnlyList<int> ids, CancellationToken ct) => conexion.ExecuteAsync(new CommandDefinition("""
        DELETE FROM finanzas.TipoGastoCuentaContable WHERE idCuentaContable=@IdCuenta;
        DELETE t FROM finanzas.TipoGastoCuentaContable t JOIN OPENJSON(@Ids) WITH (id int '$') i
            ON i.id=t.idDescripcionLiquidacion WHERE t.idUnidadOrganizacional=@Unidad;
        INSERT finanzas.TipoGastoCuentaContable (idCuentaContable,idUnidadOrganizacional,idDescripcionLiquidacion)
        SELECT @IdCuenta,@Unidad,id FROM OPENJSON(@Ids) WITH (id int '$');
        """, new { IdCuenta = idCuenta, Unidad = unidad, Ids = JsonSerializer.Serialize(ids) }, tx, cancellationToken: ct));

    private sealed record TipoGasto(int IdDescripcionLiquidacion, string Codigo, bool TipoActivo);
}
