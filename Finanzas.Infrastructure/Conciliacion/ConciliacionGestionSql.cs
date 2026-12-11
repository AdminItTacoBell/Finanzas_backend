using System.Data;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    private const string Gestion = "finanzas.ConciliacionVentasGestion";

    public async Task<ConciliacionResponse> CrearAsync(ConciliacionCrearRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct)
    {
        var tiendas = entrada.IdsRestaurante?.Distinct().Order().ToArray() ?? [];
        if (tiendas.Length == 0 || tiendas.Except(alcance.Permitidos).Any() || entrada.IdentificadorOperacion == Guid.Empty)
            throw new InvalidOperationException("Selecciona tiendas autorizadas y una operación válida.");

        var consulta = alcance with { Desde = entrada.FechaInicio.Date, Hasta = entrada.FechaFin.Date, Proveedor = entrada.Proveedor };
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var (filas, _, _) = await EjecutarAsync(conexion, tx, Portal,
            [.. ParametrosPortal("CREAR", consulta), P("@IdUsuario", solicitud.UsuarioId),
                P("@Tiendas", JsonSerializer.Serialize(tiendas)), P("@Operacion", entrada.IdentificadorOperacion)], ct);
        var respuesta = Mapear<ConciliacionResponse>(filas.Single());
        if (Convert.ToBoolean(filas[0]["nuevo"], CultureInfo.InvariantCulture))
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, solicitud, "CONCILIACION", "CONCILIACION_LOTE",
                Id(respuesta.Id), "CREAR_BORRADOR", "Borrador de conciliación creado.",
                new { respuesta.Id, respuesta.Proveedor, respuesta.FechaInicio, respuesta.FechaFin, Tiendas = tiendas }, ct);
        await tx.CommitAsync(ct);
        return respuesta;
    }

    public Task<ConciliacionResponse> RevisarAsync(int id, long resultado, ConciliacionRevisionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct) =>
        GestionarAsync(id, "REVISAR", alcance, solicitud, ct, resultado, entrada.IdEstadoRevision,
            LeerVersion(entrada.VersionRegistro, requerida: true), entrada.Comentario);

    public Task<ConciliacionResponse> AnularAsync(int id, string motivo, AlcanceConciliacion alcance,
        ContextoOperacion solicitud, CancellationToken ct) =>
        GestionarAsync(id, "ANULAR", alcance, solicitud, ct, comentario: motivo);

    public async Task<ConciliacionResponse> ReprocesarAsync(int id, Guid operacion, AlcanceConciliacion alcance,
        ContextoOperacion solicitud, CancellationToken ct)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                return await GestionarAsync(id, "REPROCESAR", alcance, solicitud, ct, operacion: operacion);
            }
            catch (SqlException ex) when (ex.Number == 1205)
            {
                if (intento == 3)
                    throw new ConciliacionConflictoException("Otro proceso está actualizando la conciliación. Vuelve a comparar en unos segundos.", ex);
                await Task.Delay(150 * intento + Random.Shared.Next(150), ct);
            }
        }
    }

    private async Task<ConciliacionResponse> GestionarAsync(int id, string accion, AlcanceConciliacion alcance, ContextoOperacion solicitud,
        CancellationToken ct, long? resultado = null, int? estado = null, byte[]? version = null, string? comentario = null, Guid? operacion = null)
    {
        if (comentario?.Length > 1500)
            throw new InvalidOperationException("El comentario supera 1500 caracteres.");
        var corte = await ObtenerAsync(id, alcance, ct) ?? throw new KeyNotFoundException();
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);

        if (accion == "REPROCESAR")
        {
            var tiendas = JsonSerializer.Deserialize<int[]>(corte.AlcanceTiendasJson);
            if (tiendas is not { Length: > 0 } || tiendas.Except(alcance.Permitidos).Any())
                throw new KeyNotFoundException();
            var reanudado = await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.ConciliacionVenta SET idEstadoConciliacion=2002,etapaProcesamiento='EN_COLA_ARCHIVO',
                    intentosProcesamiento=0,identificadorProceso=NULL,fechaBloqueoHasta=NULL,fechaFinProceso=NULL,mensajeError=NULL,
                    modificadoPor=@UsuarioId,fechaModificado=GETUTCDATE()
                WHERE idConciliacionVenta=@Id AND idPais=@IdPais AND estado=1 AND versionConciliador='recepcion-async-1'
                    AND etapaProcesamiento='ERROR_ARCHIVO' AND idEstadoConciliacion=2005;
                """, new { Id = id, alcance.IdPais, solicitud.UsuarioId }, tx, cancellationToken: ct));
            var enRecepcion = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM finanzas.ConciliacionVenta WHERE idConciliacionVenta=@Id
                AND versionConciliador='recepcion-async-1' AND estado=1 AND idEstadoConciliacion IN (2002,2003);
                """, new { Id = id }, tx, cancellationToken: ct));
            if (enRecepcion > 0)
            {
                if (reanudado == 1)
                    await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, solicitud, "CONCILIACION", "CONCILIACION_LOTE",
                        Id(id), "REINTENTAR_ARCHIVO", "Se reanudó el guardado desde el original.", null, ct);
                var actual = await ObtenerEnTransaccionAsync(conexion, tx, id, alcance, ct);
                await tx.CommitAsync(ct);
                return actual;
            }
        }

        var (filas, _, _) = await EjecutarAsync(conexion, tx, Gestion,
            [.. ParametrosAlcance(alcance), P("@Accion", accion), P("@IdConciliacion", id), P("@IdUsuario", solicitud.UsuarioId),
                P("@IdResultado", resultado), P("@IdEstadoRevision", estado), ParametroVersion(version),
                P("@Comentario", comentario), P("@Operacion", operacion)], ct);
        var destino = Convert.ToInt32(filas.Single()["id"], CultureInfo.InvariantCulture);
        if (accion == "REPROCESAR")
        {
            var (archivos, _, _) = await EjecutarAsync(conexion, tx, "finanzas.ConciliacionVentasConsolidar",
                [.. ParametrosAlcance(alcance), P("@IdConciliacion", destino), P("@IdUsuario", solicitud.UsuarioId)], ct);
            var agregados = Convert.ToInt32(archivos.Single()["agregados"], CultureInfo.InvariantCulture);
            if (agregados > 0)
                await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, solicitud, "CONCILIACION", "CONCILIACION_LOTE",
                    Id(destino), "CONSOLIDAR_ORIGINALES", "Se incluyeron originales validados del periodo y su frontera de liquidación.",
                    new { IdConciliacion = destino, ArchivosAgregados = agregados }, ct);
        }
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, solicitud, "CONCILIACION",
            resultado.HasValue ? "CONCILIACION_RESULTADO" : "CONCILIACION_LOTE", Id(resultado ?? id), accion,
            accion == "REPROCESAR" ? "Nueva revisión creada. Se conserva el histórico anterior." : "Seguimiento de conciliación actualizado.",
            new { IdConciliacion = id, IdNuevo = destino, IdResultado = resultado, IdEstadoRevision = estado, Comentario = comentario }, ct);
        var respuesta = await ObtenerEnTransaccionAsync(conexion, tx, destino, alcance, ct);
        await tx.CommitAsync(ct);
        return respuesta;
    }

    public Task<ConciliacionObservacionTienda> GuardarObservacionTiendaAsync(int id, int restaurante, ConciliacionObservacionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct) =>
        GuardarObservacionAsync<ConciliacionObservacionTienda>("finanzas.ConciliacionVentasObservacionesTiendas", "CONCILIACION_OBSERVACION_TIENDA",
            $"{id}:{restaurante}", alcance, solicitud, ct,
            [P("@Accion", "GUARDAR"), P("@IdConciliacion", id), P("@IdRestaurante", restaurante),
                P("@Observaciones", ValidarObservacion(entrada.Observaciones)), ParametroVersion(LeerVersion(entrada.VersionRegistro, requerida: false))],
            new { IdConciliacion = id, IdRestaurante = restaurante, Observaciones = entrada.Observaciones.Trim() });

    public Task<ConciliacionObservacionPartida> GuardarObservacionPartidaAsync(int id, long resultado, ConciliacionObservacionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct) =>
        GuardarObservacionAsync<ConciliacionObservacionPartida>(Gestion, "CONCILIACION_RESULTADO", Id(resultado),
            alcance, solicitud, ct,
            [P("@Accion", "OBSERVACION"), P("@IdConciliacion", id), P("@IdResultado", resultado),
                P("@Comentario", ValidarObservacion(entrada.Observaciones)), ParametroVersion(LeerVersion(entrada.VersionRegistro, requerida: true))],
            new { IdConciliacion = id, IdResultado = resultado, Observaciones = entrada.Observaciones.Trim() });

    private async Task<T> GuardarObservacionAsync<T>(string procedimiento, string entidad, string idRegistro,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct,
        SqlParameter[] parametros, object estadoNuevo)
    {
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var (filas, _, _) = await EjecutarAsync(conexion, tx, procedimiento,
            [.. ParametrosAlcance(alcance), P("@IdUsuario", solicitud.UsuarioId), .. parametros], ct);
        var fila = filas.Single();
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, solicitud, "CONCILIACION", entidad, idRegistro, "GUARDAR_OBSERVACION",
            "Observación de conciliación guardada.", estadoNuevo, ct,
            new { Observaciones = fila.GetValueOrDefault("observacionesAnteriores") });
        await tx.CommitAsync(ct);
        return Mapear<T>(fila);
    }

    private async Task<ConciliacionResponse> ObtenerEnTransaccionAsync(System.Data.Common.DbConnection conexion,
        System.Data.Common.DbTransaction tx, int id, AlcanceConciliacion alcance, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarAsync(conexion, tx, Portal,
            [.. ParametrosPortal("DETALLE", alcance), P("@IdConciliacion", id)], ct);
        return filas.Count == 0 ? throw new KeyNotFoundException() : Mapear<ConciliacionResponse>(filas[0]);
    }

    private static string ValidarObservacion(string? texto) =>
        texto is null || texto.Length > 1500 ? throw new InvalidOperationException("La observación admite hasta 1500 caracteres.") : texto.Trim();

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static byte[]? LeerVersion(string? version, bool requerida)
    {
        if (version is null && !requerida) return null;
        if (version?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true) version = version[2..];
        if (version?.Length == 16)
        {
            try { return Convert.FromHexString(version); }
            catch (FormatException) { }
        }
        throw new InvalidOperationException("Actualiza el registro antes de guardar. La versión no es válida.");
    }

    private static SqlParameter ParametroVersion(byte[]? version) =>
        new("@Version", SqlDbType.VarBinary, 8) { Value = (object?)version ?? DBNull.Value };
}
