using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<CierreChequeListado?> ResolverCierreAsync(int idCierre, bool validar, ResolverCierreCheque solicitud,
        ContextoOperacion contexto, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var cierre = await conexion.QuerySingleOrDefaultAsync<EstadoParaResolver>(new CommandDefinition("""
            SELECT idCheque,idEstado FROM finanzas.CierreCheque WITH (UPDLOCK,HOLDLOCK) WHERE idCierreCheque=@IdCierre;
            """, new { IdCierre = idCierre }, transaccion, cancellationToken: ct));
        if (cierre is null)
            return null;
        if (cierre.IdEstado != 1250)
            throw new EscrituraChequeInvalidaException(validar ? "Solo se pueden validar cierres en estado ENVIADO."
                : "Solo se pueden rechazar cierres en estado ENVIADO.");
        if (!validar && string.IsNullOrWhiteSpace(solicitud.Comentario))
            throw new EscrituraChequeInvalidaException("Debes ingresar el motivo de rechazo del cierre.");

        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, cierre.IdCheque, ct)
            ?? throw new EscrituraChequeInvalidaException("El cheque asociado al cierre no existe.");
        var usuario = referencias.Usuario.FirstOrDefault(x => x.IdUsuario == cheque.IdUsuarioAsignado)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió al operador del cheque.");
        var banco = referencias.Banco.FirstOrDefault(x => x.IdBanco == cheque.IdBanco);
        var ubicacion = referencias.Ubicacion.FirstOrDefault(x => x.IdUbicacion == cheque.IdUbicacion);
        var motivo = validar ? null : Limitar(solicitud.Comentario?.Trim(), 255);
        var parametros = new DynamicParameters(new
        {
            IdCierre = idCierre, cierre.IdCheque, Validar = validar, contexto.UsuarioId, Motivo = motivo,
            ComentarioValidacion = validar ? "Cheque validado correctamente." : null,
            IdEstadoCierre = validar ? 1251 : 1252, IdEstadoCheque = validar ? 1204 : 1203,
            EstadoCierre = validar ? "VALIDADO" : "RECHAZADO", EstadoCheque = validar ? "CERRADO" : "CIERRE_RECHAZADO",
            Accion = validar ? "VALIDAR_CIERRE_CHEQUE" : "RECHAZAR_CIERRE_CHEQUE",
            Descripcion = validar ? "Cierre de cheque validado por finanzas." : "Cierre de cheque rechazado por finanzas.",
            IpOrigen = Limitar(contexto.IpOrigen, 50),
            Detalle = solicitud.Comentario is null ? null : JsonSerializer.Serialize(solicitud.Comentario, JsonAuditoria),
            NombreUsuario = usuario.Nombre, NombreBanco = banco?.Nombre, CodigoBanco = banco?.CodigoBanco, NombreUbicacion = ubicacion?.Nombre
        });
        parametros.Add("Ahora", DateTime.UtcNow, DbType.DateTime2);
        var datos = await conexion.QuerySingleAsync<CierreChequeListado>(new CommandDefinition("""
            UPDATE finanzas.CierreCheque SET idEstado=@IdEstadoCierre, motivoRechazo=@Motivo,
                comentarioValidacion=@ComentarioValidacion, validadoPor=@UsuarioId, fechaValidacion=@Ahora
            WHERE idCierreCheque=@IdCierre;
            UPDATE finanzas.Cheque SET idEstado=@IdEstadoCheque, saldoActual=CASE WHEN @Validar=1 THEN 0 ELSE saldoActual END,
                modificadoPor=@UsuarioId, fechaModificado=@Ahora WHERE idCheque=@IdCheque;
            IF @Validar=1
            BEGIN
                UPDATE finanzas.Liquidacion SET idEstadoActual=1011,fechaCierre=@Ahora,modificadoPor=@UsuarioId,fechaModificado=@Ahora
                WHERE idCheque=@IdCheque;
                UPDATE d SET idEstadoDetalle=1105,modificadoPor=@UsuarioId,fechaModificado=@Ahora
                FROM finanzas.LiquidacionDetalle d JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
                WHERE l.idCheque=@IdCheque AND d.idEstadoDetalle=1103;
            END;
            INSERT finanzas.LiquidacionAuditoria
                (tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT 'CierreCheque',CONVERT(varchar(20),cc.idCierreCheque),@Accion,
                (SELECT cc.idCierreCheque,cc.idCheque,cc.montoGastado,cc.montoSobrante,cc.montoDepositado,cc.fotoComprobante,
                    cc.fechaDeposito,cc.fechaCierre,cc.observaciones,cc.fechaEnvio,cc.motivoRechazo,cc.comentarioValidacion,
                    cc.validadoPor,cc.fechaValidacion,cc.idEstado,@EstadoCierre AS estadoCierre
                    FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                @Descripcion,@UsuarioId,@Ahora,@IpOrigen,@Detalle
            FROM finanzas.CierreCheque cc WHERE cc.idCierreCheque=@IdCierre;

            SELECT cc.idCierreCheque,c.idCheque,c.numeroCheque,@NombreUsuario AS nombreUsuarioAsignado,
                @NombreBanco AS nombreBanco,@CodigoBanco AS codigoBanco,@NombreUbicacion AS nombreUbicacion,
                c.montoCheque,cc.montoGastado,cc.montoSobrante,cc.montoDepositado,cc.fotoComprobante,cc.fechaDeposito,
                cc.fechaCierre,cc.fechaEnvio,cc.observaciones,cc.motivoRechazo,cc.comentarioValidacion,cc.fechaValidacion,
                @EstadoCierre AS estadoCierre,@EstadoCheque AS estadoCheque
            FROM finanzas.CierreCheque cc JOIN finanzas.Cheque c ON c.idCheque=cc.idCheque WHERE cc.idCierreCheque=@IdCierre;
            """, parametros, transaccion, cancellationToken: ct));
        await transaccion.CommitAsync(ct);

        try
        {
            var aviso = await administracion.NotificarAsync<Publicacion>("api/internal/finanzas/cheques/cierre-resuelto", new
            {
                datos.IdCierreCheque, datos.IdCheque, datos.NumeroCheque, datos.EstadoCierre, datos.EstadoCheque,
                cheque.IdUsuarioAsignado, Comentario = validar ? solicitud.Comentario : motivo
            }, CancellationToken.None);
            if (aviso is not { Publicado: true })
                logger.LogWarning("El ERP no confirmó el aviso de resolución del cierre {IdCierre}.", idCierre);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("El cierre {IdCierre} se resolvió y el ERP no está disponible para el aviso.", idCierre);
        }
        return datos;
    }

    private sealed record EstadoParaResolver(int IdCheque, int? IdEstado);
}
