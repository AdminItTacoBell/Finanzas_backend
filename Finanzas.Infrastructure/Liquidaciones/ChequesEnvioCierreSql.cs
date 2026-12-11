using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<CierreChequeEnviado> EnviarCierreAsync(EnviarCierreCheque solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var idCheque = solicitud.IdCheque;
        var existente = await conexion.QuerySingleOrDefaultAsync<CierreParaReenviar>(new CommandDefinition("""
            SELECT idCierreCheque,idEstado,fotoComprobante FROM finanzas.CierreCheque WITH (UPDLOCK,HOLDLOCK)
            WHERE idCheque=@IdCheque;
            """, new { IdCheque = idCheque }, transaccion, cancellationToken: ct));
        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, idCheque, ct)
            ?? throw new EscrituraChequeInvalidaException("El cheque seleccionado no existe.");
        if (cheque.IdUsuarioAsignado != contexto.UsuarioId)
            throw new EscrituraChequeInvalidaException("Solo puedes cerrar cheques asignados a tu usuario.");
        if (cheque.IdEstado is 1204 or 1205)
            throw new EscrituraChequeInvalidaException("El cheque ya no está disponible para cierre.");

        var pendientes = await conexion.QuerySingleAsync<LiquidacionesBloqueantes>(new CommandDefinition("""
            SELECT COUNT(CASE WHEN idEstadoActual=1000 THEN 1 END) AS gerencia,
                   COUNT(CASE WHEN idEstadoActual=1004 THEN 1 END) AS finanzas
            FROM finanzas.Liquidacion WHERE idCheque=@IdCheque AND idEstadoActual IN (1000,1004);
            """, new { IdCheque = idCheque }, transaccion, cancellationToken: ct));
        if (pendientes.Gerencia > 0 || pendientes.Finanzas > 0)
        {
            var partes = new List<string>();
            if (pendientes.Gerencia > 0)
                partes.Add($"{pendientes.Gerencia} liquidación(es) pendiente(s) de aprobación del Gerente de Logística");
            if (pendientes.Finanzas > 0)
                partes.Add($"{pendientes.Finanzas} liquidación(es) pendiente(s) de validación financiera");
            throw new EscrituraChequeInvalidaException($"No puedes cerrar el cheque todavía. Existen: {string.Join(" y ", partes)}. "
                + "Todas las liquidaciones deben pasar por revisión del Gerente y validación financiera antes de cerrar el cheque.");
        }

        var sobrante = Math.Round(cheque.SaldoActual, 2);
        var montoDepositado = Math.Round(solicitud.MontoDepositado, 2);
        if (montoDepositado < 0)
            throw new EscrituraChequeInvalidaException("El monto depositado no puede ser negativo.");
        if (montoDepositado > sobrante)
            throw new EscrituraChequeInvalidaException("El monto depositado no puede ser mayor al saldo sobrante del cheque.");
        if (existente?.IdEstado == 1251)
            throw new EscrituraChequeInvalidaException("Este cheque ya fue validado por Finanzas y no puede reenviarse.");
        if (solicitud.Comprobante is null && string.IsNullOrWhiteSpace(existente?.FotoComprobante))
            throw new EscrituraChequeInvalidaException("Debes adjuntar el comprobante para enviar el cierre, aunque el monto depositado sea cero.");

        var ahora = DateTime.UtcNow;
        var foto = solicitud.Comprobante is { } archivo
            ? await archivos.SubirAsync(idCheque, archivo.NombreArchivo, archivo.Contenido, ct) : existente!.FotoComprobante;
        var parametros = new DynamicParameters(new
        {
            IdCierre = existente?.IdCierreCheque, IdCheque = idCheque, MontoGastado = Math.Round(cheque.MontoCheque - cheque.SaldoActual, 2),
            MontoSobrante = sobrante, MontoDepositado = montoDepositado, Foto = Limitar(foto, 500), FechaDeposito = solicitud.FechaDeposito?.Date,
            Observaciones = Limitar(solicitud.Observaciones?.Trim(), 255), contexto.UsuarioId, IpOrigen = Limitar(contexto.IpOrigen, 50),
            Detalle = JsonSerializer.Serialize(new
            {
                solicitud.IdCheque, solicitud.MontoDepositado, solicitud.FechaDeposito, solicitud.Observaciones,
                TieneComprobante = solicitud.Comprobante is not null, NombreArchivo = solicitud.Comprobante?.NombreArchivo,
                LongitudArchivo = solicitud.Comprobante?.Contenido.LongLength
            }, JsonAuditoria)
        });
        parametros.Add("Ahora", ahora, DbType.DateTime2);
        var datos = await conexion.QuerySingleAsync<CierreChequeEnviado>(new CommandDefinition("""
            SET NOCOUNT ON;
            DECLARE @IdActual int=@IdCierre;
            IF @IdActual IS NULL
            BEGIN
                INSERT finanzas.CierreCheque (idCheque,montoGastado,montoSobrante,montoDepositado,fotoComprobante,
                    fechaDeposito,fechaCierre,fechaEnvio,observaciones,idEstado)
                VALUES (@IdCheque,@MontoGastado,@MontoSobrante,@MontoDepositado,@Foto,@FechaDeposito,@Ahora,@Ahora,@Observaciones,1250);
                SET @IdActual=CONVERT(int,SCOPE_IDENTITY());
            END
            ELSE
                UPDATE finanzas.CierreCheque SET montoGastado=@MontoGastado,montoSobrante=@MontoSobrante,montoDepositado=@MontoDepositado,
                    fotoComprobante=@Foto,fechaDeposito=@FechaDeposito,fechaCierre=@Ahora,fechaEnvio=@Ahora,observaciones=@Observaciones,
                    comentarioValidacion=NULL,validadoPor=NULL,fechaValidacion=NULL,idEstado=1250 WHERE idCierreCheque=@IdActual;

            UPDATE finanzas.Cheque SET idEstado=1202,modificadoPor=@UsuarioId,fechaModificado=@Ahora WHERE idCheque=@IdCheque;
            INSERT finanzas.LiquidacionAuditoria
                (tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT 'CierreCheque',CONVERT(varchar(20),@IdCheque),
                CASE WHEN @IdCierre IS NULL THEN 'CREAR_CIERRE_CHEQUE' ELSE 'REENVIAR_CIERRE_CHEQUE' END,
                (SELECT cc.idCierreCheque,cc.idCheque,cc.montoGastado,cc.montoSobrante,cc.montoDepositado,cc.fotoComprobante,
                    cc.fechaDeposito,cc.fechaCierre,cc.observaciones,cc.fechaEnvio,cc.motivoRechazo,cc.comentarioValidacion,
                    cc.validadoPor,cc.fechaValidacion,cc.idEstado,'ENVIADO' AS estadoCierre FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                CASE WHEN @IdCierre IS NULL THEN 'Cierre de cheque enviado a Finanzas.' ELSE 'Cierre de cheque reenviado a Finanzas.' END,
                @UsuarioId,@Ahora,@IpOrigen,@Detalle FROM finanzas.CierreCheque cc WHERE cc.idCierreCheque=@IdActual;

            SELECT idCierreCheque,idCheque,montoGastado,montoSobrante,montoDepositado,fotoComprobante,fechaDeposito,fechaCierre,fechaEnvio,
                motivoRechazo,comentarioValidacion,fechaValidacion,'ENVIADO' AS estadoCierre
            FROM finanzas.CierreCheque WHERE idCierreCheque=@IdActual;
            """, parametros, transaccion, cancellationToken: ct));
        await transaccion.CommitAsync(ct);
        try
        {
            var aviso = await administracion.NotificarAsync<Publicacion>("api/internal/finanzas/cheques/cierre-enviado", new
            {
                datos.IdCierreCheque, datos.IdCheque, cheque.NumeroCheque, datos.EstadoCierre, EstadoCheque = "PENDIENTE_VALIDACION",
                Reenvio = existente is not null, cheque.CreadoPor, cheque.IdUsuarioAsignado, datos.MontoGastado, datos.MontoSobrante
            }, CancellationToken.None);
            if (aviso is not { Publicado: true })
                logger.LogWarning("El ERP no confirmó el aviso de envío del cierre {IdCierre}.", datos.IdCierreCheque);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("El cierre {IdCierre} se guardó y el ERP no está disponible para el aviso.", datos.IdCierreCheque);
        }
        return datos;
    }

    private sealed record CierreParaReenviar(int IdCierreCheque, int? IdEstado, string? FotoComprobante);
    private sealed record LiquidacionesBloqueantes(int Gerencia, int Finanzas);
}
