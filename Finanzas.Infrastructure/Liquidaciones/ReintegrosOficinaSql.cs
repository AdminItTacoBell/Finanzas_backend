using System.Data.Common;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class ReintegrosOficinaSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp) : IReintegrosOficina
{
    private const int AprobadaFinanzas = 1005;
    private const int LiquidacionPendienteReintegro = 1008;
    private const int LiquidacionPagada = 1010;
    private const int ReintegroPendiente = 1300;
    private const int ReintegroProgramado = 1301;
    private const int ReintegroPagado = 1303;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ViaticoOficinaReintegro?> ProgramarAsync(int idLiquidacion, ProgramarReintegro datos,
        ContextoOperacion contexto, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var liquidacion = await CargarLiquidacionAsync(conexion, transaccion, idLiquidacion, ct);
        if (liquidacion is null)
            return null;
        if (liquidacion.IdEstadoActual is not (AprobadaFinanzas or LiquidacionPendienteReintegro))
            throw new ReintegroOficinaInvalidoException("Solo se pueden programar reintegros para liquidaciones aprobadas por Finanzas o pendientes de reintegro.");

        var cuenta = await CargarCuentaAsync(conexion, transaccion, datos.IdUsuarioCuentaBancaria, ct);
        if (cuenta is not { Estado: true })
            throw new ReintegroOficinaInvalidoException("La cuenta bancaria seleccionada no existe o no está activa.");
        if (cuenta.IdUsuario != liquidacion.IdUsuarioSolicitante)
            throw new ReintegroOficinaInvalidoException("La cuenta bancaria seleccionada no pertenece al solicitante de la liquidación.");

        var monto = liquidacion.MontoAprobado ?? liquidacion.MontoTotal;
        if (monto <= 0)
            throw new ReintegroOficinaInvalidoException("La liquidación no tiene un monto válido para reintegrar.");
        var existente = await CargarReintegroAsync(conexion, transaccion, idLiquidacion, ct);
        if (existente?.IdEstado == ReintegroPagado)
            throw new ReintegroOficinaInvalidoException("Este reintegro ya fue marcado como pagado y no puede reprogramarse.");

        var estado = datos.FechaProgramadaPago.HasValue ? ReintegroProgramado : ReintegroPendiente;
        var reintegro = new Reintegro(existente?.IdLiquidacionReintegro ?? 0, idLiquidacion,
            datos.IdUsuarioCuentaBancaria, monto, datos.FechaProgramadaPago?.Date, null, null,
            Normalizar(datos.Observaciones, 300), existente?.IdCuentaContable, estado);
        if (existente is null)
        {
            var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT finanzas.LiquidacionReintegro (idLiquidacion, idUsuarioCuentaBancaria, montoReintegro,
                    fechaProgramadaPago, observaciones, idEstado)
                OUTPUT INSERTED.idLiquidacionReintegro
                VALUES (@IdLiquidacion, @IdUsuarioCuentaBancaria, @MontoReintegro, @FechaProgramadaPago, @Observaciones, @IdEstado);
                """, reintegro, transaccion, cancellationToken: ct));
            reintegro = reintegro with { IdLiquidacionReintegro = id };
        }
        else
        {
            await ActualizarReintegroAsync(conexion, transaccion, reintegro, ct);
        }

        var respuesta = Mapear(liquidacion, cuenta, reintegro, referencias, "PENDIENTE_REINTEGRO",
            CodigoReintegro(estado));
        await RegistrarCambioAsync(conexion, transaccion, reintegro, LiquidacionPendienteReintegro, contexto,
            existente is null ? "CREAR_REINTEGRO" : "ACTUALIZAR_REINTEGRO",
            existente is null ? "Reintegro generado por finanzas." : "Reintegro actualizado por finanzas.",
            existente is null ? "Reintegro generado para viaticos de oficina." : "Reintegro actualizado para viaticos de oficina.", datos, ct);
        await transaccion.CommitAsync(ct);
        return respuesta;
    }

    public async Task<ViaticoOficinaReintegro?> PagarAsync(int idReintegro, PagarReintegro datos, ContextoOperacion contexto, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var idLiquidacion = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT idLiquidacion FROM finanzas.LiquidacionReintegro WHERE idLiquidacionReintegro = @idReintegro;
            """, new { idReintegro }, cancellationToken: ct));
        if (!idLiquidacion.HasValue)
            return null;

        var referencias = await ReferenciasAsync(ct);
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var liquidacion = await CargarLiquidacionAsync(conexion, transaccion, idLiquidacion.Value, ct)
            ?? throw new ReintegroOficinaInvalidoException("La liquidación asociada al reintegro no existe.");
        var reintegro = await CargarReintegroAsync(conexion, transaccion, idLiquidacion.Value, ct);
        if (reintegro?.IdLiquidacionReintegro != idReintegro)
            return null;
        if (reintegro.IdEstado == ReintegroPagado)
            throw new ReintegroOficinaInvalidoException("Este reintegro ya fue marcado como pagado.");

        reintegro = reintegro with
        {
            FechaPago = datos.FechaPago?.Date ?? DateTime.UtcNow.Date,
            ReferenciaPago = Normalizar(datos.ReferenciaPago, 30),
            Observaciones = Normalizar(datos.Observaciones, 300) ?? reintegro.Observaciones,
            IdEstado = ReintegroPagado
        };
        var cuenta = reintegro.IdUsuarioCuentaBancaria is int idCuenta ? await CargarCuentaAsync(conexion, transaccion, idCuenta, ct) : null;
        var respuesta = Mapear(liquidacion, cuenta, reintegro, referencias, "PAGADA", "PAGADA");
        await ActualizarReintegroAsync(conexion, transaccion, reintegro, ct);
        await RegistrarCambioAsync(conexion, transaccion, reintegro, LiquidacionPagada, contexto, "MARCAR_REINTEGRO_PAGADO",
            "Reintegro marcado como pagado por finanzas.", "Reintegro marcado como pagado.", datos, ct);
        await transaccion.CommitAsync(ct);
        return respuesta;
    }

    private async Task<Referencias> ReferenciasAsync(CancellationToken ct) =>
        await erp.GetAsync<Referencias>("api/internal/finanzas/listados-liquidaciones", ct)
        ?? throw new ExternalServiceUnavailableException("No se pudieron consultar las referencias del reintegro.");

    private static ViaticoOficinaReintegro Mapear(Liquidacion liquidacion, Cuenta? cuenta, Reintegro reintegro,
        Referencias referencias, string estadoLiquidacion, string estadoReintegro)
    {
        var solicitante = referencias.Usuario.FirstOrDefault(x => x.IdUsuario == liquidacion.IdUsuarioSolicitante)
            ?? throw new ReintegroOficinaInvalidoException("El solicitante de la liquidación no existe en Administración.");
        return new(reintegro.IdLiquidacionReintegro, liquidacion.IdLiquidacion, liquidacion.NumeroLiquidacion,
            referencias.Ubicacion.FirstOrDefault(x => x.IdUbicacion == liquidacion.IdUbicacion)?.Nombre ?? "Sin ubicacion",
            liquidacion.IdUsuarioSolicitante, solicitante.Nombre, reintegro.MontoReintegro, reintegro.IdUsuarioCuentaBancaria,
            cuenta?.NombreCuenta, cuenta?.NumeroCuenta, referencias.Banco.FirstOrDefault(x => x.IdBanco == cuenta?.IdBanco)?.Nombre,
            estadoReintegro, estadoLiquidacion, liquidacion.FechaCreado, liquidacion.FechaAprobacion, reintegro.FechaProgramadaPago,
            reintegro.FechaPago, reintegro.ReferenciaPago, reintegro.Observaciones);
    }

    private static Task<Liquidacion?> CargarLiquidacionAsync(DbConnection cn, DbTransaction tx, int idLiquidacion, CancellationToken ct) =>
        cn.QuerySingleOrDefaultAsync<Liquidacion>(new CommandDefinition("""
            SELECT l.idLiquidacion, l.numeroLiquidacion, l.idUsuarioSolicitante, l.idUbicacion, l.idEstadoActual,
                l.montoTotal, l.montoAprobado, l.fechaCreado, l.fechaAprobacion
            FROM finanzas.Liquidacion l WITH (UPDLOCK, HOLDLOCK)
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = l.idTipoLiquidacion
            WHERE l.idLiquidacion = @idLiquidacion AND t.codigo IN ('VIATICO_OFICINA', 'VIATICO_EMPLEADO', 'CAJA_CHICA_CAR');
            """, new { idLiquidacion }, tx, cancellationToken: ct));

    private static Task<Reintegro?> CargarReintegroAsync(DbConnection cn, DbTransaction tx, int idLiquidacion, CancellationToken ct) =>
        cn.QuerySingleOrDefaultAsync<Reintegro>(new CommandDefinition("""
            SELECT idLiquidacionReintegro, idLiquidacion, idUsuarioCuentaBancaria, montoReintegro,
                fechaProgramadaPago, fechaPago, referenciaPago, observaciones, idCuentaContable, idEstado
            FROM finanzas.LiquidacionReintegro WITH (UPDLOCK, HOLDLOCK) WHERE idLiquidacion = @idLiquidacion;
            """, new { idLiquidacion }, tx, cancellationToken: ct));

    private static Task<Cuenta?> CargarCuentaAsync(DbConnection cn, DbTransaction tx, int idCuenta, CancellationToken ct) =>
        cn.QuerySingleOrDefaultAsync<Cuenta>(new CommandDefinition("""
            SELECT idUsuario, idBanco, nombreCuenta, numeroCuenta, estado
            FROM finanzas.UsuarioCuentaBancaria WITH (HOLDLOCK) WHERE idUsuarioCuentaBancaria = @idCuenta;
            """, new { idCuenta }, tx, cancellationToken: ct));

    private static Task ActualizarReintegroAsync(DbConnection cn, DbTransaction tx, Reintegro reintegro, CancellationToken ct) =>
        cn.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.LiquidacionReintegro SET idUsuarioCuentaBancaria = @IdUsuarioCuentaBancaria, montoReintegro = @MontoReintegro,
                fechaProgramadaPago = @FechaProgramadaPago, fechaPago = @FechaPago, referenciaPago = @ReferenciaPago,
                observaciones = @Observaciones, idEstado = @IdEstado
            WHERE idLiquidacionReintegro = @IdLiquidacionReintegro;
            """, reintegro, tx, cancellationToken: ct));

    private static Task RegistrarCambioAsync(DbConnection cn, DbTransaction tx, Reintegro reintegro, int estadoLiquidacion,
        ContextoOperacion contexto, string accion, string comentario, string descripcion, object solicitud, CancellationToken ct) =>
        cn.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET idEstadoActual = @estadoLiquidacion, modificadoPor = @usuario, fechaModificado = @fecha
            WHERE idLiquidacion = @IdLiquidacion;
            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion, idEstado, comentario, usuarioAccion, fechaAccion)
            VALUES (@IdLiquidacion, @estadoLiquidacion, @comentario, @usuario, @fecha);
            INSERT finanzas.LiquidacionAuditoria (idLiquidacion, tablaAfectada, idRegistroAfectado, accion, estadoActual,
                descripcion, usuarioAccion, fechaAccion, ipOrigen, detalleJson)
            VALUES (@IdLiquidacion, 'LiquidacionReintegro', @registro, @accion, @estadoActual,
                @descripcion, @usuario, @fecha, @ip, @detalle);
            """, new
        {
            reintegro.IdLiquidacion, estadoLiquidacion, usuario = contexto.UsuarioId, fecha = DateTime.UtcNow, comentario,
            registro = reintegro.IdLiquidacionReintegro.ToString(), accion, estadoActual = FotoAuditoria(reintegro),
            descripcion, ip = Normalizar(contexto.IpOrigen, 50), detalle = JsonSerializer.Serialize(solicitud, Json)
        }, tx, cancellationToken: ct));

    private static string? Normalizar(string? texto, int maximo) =>
        texto?.Trim() is { Length: > 0 } valor ? valor[..Math.Min(valor.Length, maximo)] : null;

    private static string CodigoReintegro(int estado) => estado switch
    {
        ReintegroPagado => "PAGADA",
        ReintegroProgramado => "PROGRAMADO",
        _ => "PENDIENTE_REINTEGRO"
    };

    private static string FotoAuditoria(Reintegro reintegro)
    {
        var contenido = JsonSerializer.SerializeToNode(reintegro, Json)!.AsObject();
        contenido["estadoReintegro"] = CodigoReintegro(reintegro.IdEstado);
        return contenido.ToJsonString(Json);
    }

    private sealed record Liquidacion(int IdLiquidacion, string NumeroLiquidacion, int IdUsuarioSolicitante, int? IdUbicacion,
        int IdEstadoActual, decimal MontoTotal, decimal? MontoAprobado, DateTime FechaCreado, DateTime? FechaAprobacion);
    private sealed record Cuenta(int IdUsuario, int IdBanco, string NombreCuenta, string NumeroCuenta, bool Estado);
    private sealed record Reintegro(int IdLiquidacionReintegro, int IdLiquidacion, int? IdUsuarioCuentaBancaria, decimal MontoReintegro,
        DateTime? FechaProgramadaPago, DateTime? FechaPago, string? ReferenciaPago, string? Observaciones, int? IdCuentaContable, int IdEstado);
    private sealed record Usuario(int IdUsuario, string Nombre);
    private sealed record Ubicacion(int IdUbicacion, string Nombre);
    private sealed record Banco(int IdBanco, string Nombre);
    private sealed record Referencias(Usuario[] Usuario, Ubicacion[] Ubicacion, Banco[] Banco);
}
