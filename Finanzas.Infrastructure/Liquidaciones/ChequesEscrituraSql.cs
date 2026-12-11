using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    private const int EstadoChequeAsignado = 1200;
    private const int EstadoChequeEnUso = 1201;
    private static readonly JsonSerializerOptions JsonAuditoria = new(JsonSerializerDefaults.Web);

    public async Task<ChequeListado?> ExtenderPlazoAsync(int idCheque, ExtensionPlazoCheque solicitud, ContextoOperacion contexto,
        CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, idCheque, ct);
        if (cheque is null)
            return null;

        var fechaActual = DateTime.UtcNow;
        var fechaLimite = ValidarExtension(cheque, solicitud, fechaActual.AddHours(-6).Date);
        var estadoAnterior = new
        {
            cheque.IdCheque, cheque.NumeroCheque, cheque.FechaVencimiento,
            FechaLimiteRegistro = (cheque.FechaLimiteRegistro ?? cheque.FechaVencimiento)!.Value.Date
        };
        var estadoNuevo = estadoAnterior with { FechaLimiteRegistro = fechaLimite };
        cheque = cheque with { FechaLimiteRegistro = fechaLimite };
        await GuardarPeriodoAsync(conexion, transaccion, cheque, contexto, fechaActual, "EXTENDER_PLAZO_REGISTRO", """
            UPDATE finanzas.Cheque SET fechaLimiteRegistro = @FechaLimite, modificadoPor = @UsuarioId, fechaModificado = @FechaActual
            WHERE idCheque = @IdCheque;
            """,
            $"Plazo de registro extendido hasta {fechaLimite:dd/MM/yyyy}.", estadoNuevo,
            new { EstadoAnterior = estadoAnterior, Motivo = Limitar(solicitud.Motivo.Trim(), 500) }, ct);
        await transaccion.CommitAsync(ct);
        await PublicarChequeAsync(cheque, "PLAZO_EXTENDIDO");
        return MapearCheque(cheque, referencias);
    }

    public async Task<ChequeListado?> CorregirPeriodoAsync(int idCheque, CorreccionPeriodoCheque solicitud, ContextoOperacion contexto,
        CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, idCheque, ct);
        if (cheque is null)
            return null;

        if (string.IsNullOrWhiteSpace(solicitud.Motivo))
            throw new EscrituraChequeInvalidaException("El motivo de la corrección es obligatorio.");
        if (string.Equals(cheque.CodigoTipoLiquidacion, "CAJA_CHICA_RESTAURANTE", StringComparison.OrdinalIgnoreCase))
            throw new EscrituraChequeInvalidaException("Los cheques de caja chica restaurante no tienen periodo que corregir.");
        if (cheque.IdEstado != EstadoChequeAsignado || cheque.SaldoActual != cheque.MontoCheque)
            throw new EscrituraChequeInvalidaException("Solo se puede corregir el periodo de un cheque asignado que aún no se ha usado. Para dar más tiempo usa \"Extender plazo\".");

        var tieneLiquidaciones = await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.Liquidacion WITH (UPDLOCK, HOLDLOCK) WHERE idCheque = @IdCheque
            ) THEN 1 ELSE 0 END AS bit);
            """, new { IdCheque = idCheque }, transaccion, cancellationToken: ct));
        if (tieneLiquidaciones)
            throw new EscrituraChequeInvalidaException("El cheque ya tiene liquidaciones registradas. Su periodo ya no puede corregirse.");

        var nuevaAsignacion = solicitud.FechaAsignacion.Date;
        var nuevoVencimiento = solicitud.FechaVencimiento.Date;
        if (nuevoVencimiento < nuevaAsignacion)
            throw new EscrituraChequeInvalidaException("La fecha final del periodo no puede ser anterior a la fecha de asignación.");
        if (nuevaAsignacion == cheque.FechaAsignacion.Date && nuevoVencimiento == cheque.FechaVencimiento?.Date)
            throw new EscrituraChequeInvalidaException("El periodo indicado es igual al actual.");

        var estadoAnterior = DatosPeriodo(cheque);
        var nuevoLimite = string.Equals(cheque.CodigoTipoLiquidacion, "VIATICO_BODEGA", StringComparison.OrdinalIgnoreCase)
            ? nuevoVencimiento.AddDays(3) : nuevoVencimiento;
        cheque = cheque with
        {
            FechaAsignacion = nuevaAsignacion,
            FechaVencimiento = nuevoVencimiento,
            FechaLimiteRegistro = nuevoLimite
        };
        await GuardarPeriodoAsync(conexion, transaccion, cheque, contexto, DateTime.UtcNow, "CORREGIR_PERIODO", """
            UPDATE finanzas.Cheque
            SET fechaAsignacion = @FechaAsignacion, fechaVencimiento = @FechaVencimiento,
                fechaLimiteRegistro = @FechaLimite, modificadoPor = @UsuarioId, fechaModificado = @FechaActual
            WHERE idCheque = @IdCheque;
            """,
            $"Periodo corregido: {nuevaAsignacion:dd/MM/yyyy} - {nuevoVencimiento:dd/MM/yyyy}.", DatosPeriodo(cheque),
            new { EstadoAnterior = estadoAnterior, Motivo = Limitar(solicitud.Motivo.Trim(), 500) }, ct);
        await transaccion.CommitAsync(ct);
        await PublicarChequeAsync(cheque, "PERIODO_CORREGIDO");
        return MapearCheque(cheque, referencias);
    }

    private static object DatosPeriodo(ChequePlazo cheque) =>
        new { cheque.IdCheque, cheque.NumeroCheque, cheque.FechaAsignacion, cheque.FechaVencimiento, cheque.FechaLimiteRegistro };

    private static Task<ChequePlazo?> LeerChequeParaEscrituraAsync(DbConnection conexion, DbTransaction transaccion, int idCheque,
        CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<ChequePlazo>(new CommandDefinition("""
            SELECT c.idCheque, c.idTipoLiquidacion, t.nombre AS nombreTipoLiquidacion, t.codigo AS codigoTipoLiquidacion,
                   c.idUsuarioAsignado, c.idBanco, c.idUbicacion, c.numeroCheque, c.montoCheque, c.saldoActual,
                   c.fechaAsignacion, c.fechaVencimiento, c.fechaLimiteRegistro, c.idEstado, e.codigo AS estadoCheque,
                   c.fechaCreado, c.esReintegro, c.creadoPor
            FROM finanzas.Cheque c WITH (UPDLOCK, HOLDLOCK)
            INNER JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = c.idTipoLiquidacion
            INNER JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = c.idEstado
            WHERE c.idCheque = @IdCheque;
            """, new { IdCheque = idCheque }, transaccion, cancellationToken: ct));

    private static Task GuardarPeriodoAsync(DbConnection conexion, DbTransaction transaccion, ChequePlazo cheque,
        ContextoOperacion contexto, DateTime fechaActual, string accion, string actualizar, string descripcion, object estadoNuevo,
        object detalle, CancellationToken ct)
    {
        var parametros = ParametrosConAuditoria(cheque, contexto, fechaActual, accion, descripcion, estadoNuevo, detalle);
        parametros.Add("FechaAsignacion", cheque.FechaAsignacion, DbType.Date);
        parametros.Add("FechaVencimiento", cheque.FechaVencimiento, DbType.Date);
        parametros.Add("FechaLimite", cheque.FechaLimiteRegistro, DbType.Date);
        return GuardarCambioAsync(conexion, transaccion, actualizar, parametros, ct);
    }

    private static DynamicParameters ParametrosConAuditoria(ChequePlazo cheque, ContextoOperacion contexto,
        DateTime fechaActual, string accion, string descripcion, object estadoNuevo, object detalle)
    {
        var parametros = new DynamicParameters(new
        {
            cheque.IdCheque,
            IdRegistro = cheque.IdCheque.ToString(CultureInfo.InvariantCulture),
            contexto.UsuarioId,
            Accion = accion,
            EstadoNuevo = JsonSerializer.Serialize(estadoNuevo, JsonAuditoria),
            Detalle = JsonSerializer.Serialize(detalle, JsonAuditoria),
            Descripcion = descripcion,
            IpOrigen = Limitar(contexto.IpOrigen, 50)
        });
        parametros.Add("FechaActual", fechaActual, DbType.DateTime2);
        return parametros;
    }

    private static Task GuardarCambioAsync(DbConnection conexion, DbTransaction transaccion, string actualizar,
        DynamicParameters parametros, CancellationToken ct) =>
        conexion.ExecuteAsync(new CommandDefinition(actualizar + "\n" + """
            INSERT INTO finanzas.LiquidacionAuditoria
                (tablaAfectada, idRegistroAfectado, accion, estadoActual, descripcion, usuarioAccion, fechaAccion, ipOrigen, detalleJson)
            VALUES ('Cheque', @IdRegistro, @Accion, @EstadoNuevo, @Descripcion,
                @UsuarioId, @FechaActual, @IpOrigen, @Detalle);
            """, parametros, transaccion, cancellationToken: ct));

    private static ChequeListado? MapearCheque(ChequePlazo cheque, Referencias referencias)
    {
        var usuario = referencias.Usuario.FirstOrDefault(x => x.IdUsuario == cheque.IdUsuarioAsignado);
        if (usuario is null)
            return null;
        var banco = referencias.Banco.FirstOrDefault(x => x.IdBanco == cheque.IdBanco);
        var ubicacion = referencias.Ubicacion.FirstOrDefault(x => x.IdUbicacion == cheque.IdUbicacion);
        return new ChequeListado(cheque.IdCheque, cheque.IdTipoLiquidacion, cheque.NombreTipoLiquidacion,
            cheque.IdUsuarioAsignado, usuario.Nombre, cheque.IdBanco, banco?.Nombre, cheque.IdUbicacion, ubicacion?.Nombre,
            cheque.NumeroCheque, cheque.MontoCheque, cheque.SaldoActual, null, cheque.FechaAsignacion, cheque.FechaVencimiento,
            cheque.FechaLimiteRegistro, cheque.EstadoCheque, cheque.FechaCreado) { EsReintegro = cheque.EsReintegro };
    }

    private async Task PublicarChequeAsync(ChequePlazo cheque, string cambio)
    {
        // La escritura ya se confirmó. El fallo de entrega de un evento de interfaz no permite repetirla.
        try
        {
            const string ruta = "api/internal/finanzas/cheques/actualizado";
            var evento = new { cheque.IdCheque, cheque.IdUsuarioAsignado, cheque.IdTipoLiquidacion, cheque.SaldoActual,
                cheque.EsReintegro, cheque.EstadoCheque, Cambio = cambio };
            var publicado = cambio == "CREADO"
                ? await administracion.NotificarAsync<Publicacion>(ruta, new { cheque.IdCheque, cheque.IdUsuarioAsignado,
                    cheque.IdTipoLiquidacion, cheque.SaldoActual, cheque.EsReintegro, cheque.EstadoCheque, Cambio = cambio,
                    cheque.NumeroCheque, cheque.IdBanco, cheque.CodigoTipoLiquidacion, cheque.MontoCheque }, CancellationToken.None)
                : await administracion.PostAsync<Publicacion>(ruta, evento, CancellationToken.None);
            if (publicado is not { Publicado: true })
                logger.LogWarning("El ERP no confirmó la notificación {Cambio} del cheque {IdCheque}.", cambio, cheque.IdCheque);
        }
        catch (ExternalServiceUnavailableException ex)
        {
            logger.LogWarning(ex, "Se registró la actualización {Cambio} del cheque {IdCheque} y falló la notificación al ERP.", cambio, cheque.IdCheque);
        }
    }

    private static DateTime ValidarExtension(ChequePlazo cheque, ExtensionPlazoCheque solicitud, DateTime hoy)
    {
        if (!string.Equals(cheque.CodigoTipoLiquidacion, "VIATICO_BODEGA", StringComparison.OrdinalIgnoreCase))
            throw new EscrituraChequeInvalidaException("El plazo adicional solo aplica a cheques de Viáticos Bodega.");
        if (cheque.IdEstado is not (EstadoChequeAsignado or EstadoChequeEnUso))
            throw new EscrituraChequeInvalidaException("Solo se puede extender un cheque asignado o en uso.");
        if (cheque.FechaVencimiento is not DateTime vencimiento)
            throw new EscrituraChequeInvalidaException("El cheque no tiene una fecha de vencimiento configurada.");
        if (string.IsNullOrWhiteSpace(solicitud.Motivo))
            throw new EscrituraChequeInvalidaException("El motivo de la extensión es obligatorio.");

        var nuevaFecha = solicitud.FechaLimiteRegistro.Date;
        var limiteActual = (cheque.FechaLimiteRegistro ?? vencimiento).Date;
        if (nuevaFecha <= limiteActual)
            throw new EscrituraChequeInvalidaException($"La nueva fecha debe ser posterior al plazo actual ({limiteActual:dd/MM/yyyy}).");
        if (nuevaFecha < hoy)
            throw new EscrituraChequeInvalidaException("La nueva fecha límite no puede estar en el pasado.");
        return nuevaFecha;
    }

    private static string? Limitar(string? valor, int longitud) => valor?.Length > longitud ? valor[..longitud] : valor;

    private sealed record Publicacion(bool Publicado);
    private sealed record ChequePlazo(int IdCheque, int IdTipoLiquidacion, string NombreTipoLiquidacion, string CodigoTipoLiquidacion,
        int IdUsuarioAsignado, int? IdBanco, int? IdUbicacion, string NumeroCheque, decimal MontoCheque, decimal SaldoActual,
        DateTime FechaAsignacion, DateTime? FechaVencimiento, DateTime? FechaLimiteRegistro, int IdEstado, string EstadoCheque,
        DateTime FechaCreado, bool EsReintegro, int CreadoPor);
}
