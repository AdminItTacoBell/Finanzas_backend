using System.Data;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql
{
    public async Task<SalidaLoteGenerada?> AprobarCajaAsync(int idLote, ContextoOperacion actor, CancellationToken ct)
    {
        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var fondos = await AbonarFondosAsync(conexion, transaccion, idLote, actor, ct);
        var detalle = await LeerDetalleSalidaAsync(conexion, TipoSalidaLote.CajaChica, idLote, ct, referencias, transaccion);
        if (detalle is null)
            return null;
        await transaccion.CommitAsync(ct);
        return new(detalle, [], fondos);
    }

    private static async Task<IReadOnlyList<FondoCajaRepuesto>> AbonarFondosAsync(IDbConnection conexion, IDbTransaction transaccion,
        int idLote, ContextoOperacion actor, CancellationToken ct)
    {
        try
        {
            var parametros = new DynamicParameters(new { IdLote = idLote, actor.UsuarioId, IpOrigen = LimitarTexto(actor.IpOrigen, 50) });
            parametros.Add("Ahora", DateTime.UtcNow, DbType.DateTime2);
            return (await conexion.QueryAsync<FondoCajaRepuesto>(new CommandDefinition("""
                SET NOCOUNT ON;
                DECLARE @Estado int, @Numero varchar(50), @Cantidad int, @MontoTotal decimal(18,2);
                SELECT @Estado=idEstado,@Numero=numeroLote,@Cantidad=cantidadRegistros,@MontoTotal=montoTotal
                FROM finanzas.LiquidacionSalidaLote WITH (UPDLOCK,HOLDLOCK)
                WHERE idLiquidacionSalidaLote=@IdLote AND tipoSalida='CAJA_CHICA_RESTAURANTE';

                IF @Estado IS NULL OR @Estado=1351 RETURN;
                IF @Estado<>1350
                    THROW 51051,'El lote debe estar generado para aplicar la reposición.',1;

                IF NOT EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle WHERE idLiquidacionSalidaLote=@IdLote)
                   OR EXISTS (
                       SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle WHERE idLiquidacionSalidaLote=@IdLote
                       GROUP BY idLiquidacionSalidaLote
                       HAVING COUNT(*)<>@Cantidad OR SUM(montoIncluido)<>@MontoTotal
                         OR COUNT(*)<>COUNT(DISTINCT idLiquidacionReintegro)
                         OR SUM(CASE WHEN montoIncluido<=0 OR idEstado<>1400 THEN 1 ELSE 0 END)>0
                   )
                    THROW 51052,'El detalle del lote está incompleto o no coincide con el total. No se aplicó el reintegro.',1;

                IF EXISTS (
                    SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                    LEFT JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
                    LEFT JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
                    WHERE d.idLiquidacionSalidaLote=@IdLote
                      AND (l.idUbicacion IS NULL OR ISNULL(l.idEstadoActual,0)<>1009 OR ISNULL(t.codigo,'')<>'CAJA_CHICA_RESTAURANTE')
                )
                    THROW 51053,'Las liquidaciones del lote deben pertenecer a Caja Chica Restaurante, tener tienda y estar en lote.',1;

                IF EXISTS (
                    SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                    LEFT JOIN finanzas.LiquidacionReintegro r ON r.idLiquidacionReintegro=d.idLiquidacionReintegro
                       AND r.idLiquidacion=d.idLiquidacion AND r.montoReintegro=d.montoIncluido AND r.idEstado=1302 AND r.fechaPago IS NULL
                    WHERE d.idLiquidacionSalidaLote=@IdLote AND (r.idLiquidacionReintegro IS NULL OR EXISTS (
                        SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle otro
                        WHERE otro.idLiquidacionSalidaLote<>@IdLote AND otro.idLiquidacionReintegro=d.idLiquidacionReintegro
                    ))
                )
                    THROW 51054,'Los reintegros no están disponibles o ya fueron incluidos en otro lote. No se abonó dinero.',1;

                DECLARE @Abonos TABLE (idUbicacion int PRIMARY KEY,idCheque int NULL,monto decimal(18,2) NOT NULL);
                WITH Totales AS (
                    SELECT l.idUbicacion,SUM(d.montoIncluido) AS monto
                    FROM finanzas.LiquidacionSalidaLoteDetalle d
                    JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
                    WHERE d.idLiquidacionSalidaLote=@IdLote
                    GROUP BY l.idUbicacion
                )
                INSERT @Abonos (idUbicacion,idCheque,monto)
                SELECT x.idUbicacion,e.idCheque,x.monto FROM Totales x
                OUTER APPLY (
                    SELECT TOP(1) c.idCheque FROM finanzas.Cheque c WITH (UPDLOCK,HOLDLOCK)
                    JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=c.idTipoLiquidacion
                    WHERE c.idUbicacion=x.idUbicacion AND t.codigo='CAJA_CHICA_RESTAURANTE' AND c.idEstado IN (1200,1201)
                    ORDER BY CASE WHEN c.idEstado=1201 THEN 0 ELSE 1 END,c.fechaAsignacion DESC,c.idCheque DESC
                ) e;
                IF EXISTS (SELECT 1 FROM @Abonos WHERE idCheque IS NULL)
                    THROW 51055,'Una o más tiendas no tienen un fondo activo de Caja Chica Restaurante. No se aplicó ningún reintegro.',1;

                UPDATE c SET saldoActual=c.saldoActual+a.monto,modificadoPor=@UsuarioId,fechaModificado=@Ahora
                FROM finanzas.Cheque c JOIN @Abonos a ON a.idCheque=c.idCheque;
                INSERT finanzas.LiquidacionAuditoria
                    (tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
                SELECT 'Cheque',CONVERT(varchar(20),c.idCheque),'REPONER_FONDO_CAJA_CHICA',
                    (SELECT c.idCheque,c.idTipoLiquidacion,c.idUsuarioAsignado,c.idBanco,c.idUbicacion,c.numeroCheque,c.esReintegro,
                        c.montoCheque,c.saldoActual,c.fechaAsignacion,c.fechaVencimiento,c.fechaLimiteRegistro,c.idEstado,c.creadoPor,
                        c.fechaCreado,c.modificadoPor,c.fechaModificado,CASE WHEN c.idEstado=1201 THEN 'EN_USO' ELSE 'ASIGNADO' END AS estadoCheque
                        FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                    CONCAT('Reposicion ',FORMAT(a.monto,'N2','en-US'),' del lote ',@Numero,'.'),@UsuarioId,@Ahora,@IpOrigen,
                    (SELECT @IdLote AS idLote,a.idUbicacion,a.monto FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
                FROM finanzas.Cheque c JOIN @Abonos a ON a.idCheque=c.idCheque;

                UPDATE r SET idEstado=1303,fechaPago=@Ahora,referenciaPago=@Numero FROM finanzas.LiquidacionReintegro r
                JOIN finanzas.LiquidacionSalidaLoteDetalle d ON d.idLiquidacionReintegro=r.idLiquidacionReintegro
                WHERE d.idLiquidacionSalidaLote=@IdLote;
                UPDATE l SET idEstadoActual=1010,modificadoPor=@UsuarioId,fechaModificado=@Ahora
                FROM finanzas.Liquidacion l WHERE EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                    WHERE d.idLiquidacionSalidaLote=@IdLote AND d.idLiquidacion=l.idLiquidacion);
                INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
                SELECT DISTINCT idLiquidacion,1010,CONCAT(N'Reintegro aprobado — lote ',@Numero),@UsuarioId,@Ahora
                FROM finanzas.LiquidacionSalidaLoteDetalle WHERE idLiquidacionSalidaLote=@IdLote;
                UPDATE finanzas.LiquidacionSalidaLoteDetalle SET idEstado=1401 WHERE idLiquidacionSalidaLote=@IdLote;
                UPDATE finanzas.LiquidacionSalidaLote SET idEstado=1351 WHERE idLiquidacionSalidaLote=@IdLote;

                INSERT finanzas.LiquidacionAuditoria
                    (tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen)
                SELECT 'LiquidacionSalidaLote',CONVERT(varchar(20),sl.idLiquidacionSalidaLote),'APLICAR_REINTEGRO_LOTE',
                    (SELECT sl.idLiquidacionSalidaLote,sl.tipoSalida,sl.numeroLote,sl.archivoSalidaUrl AS archivoUrl,sl.montoTotal,
                        sl.cantidadRegistros,sl.generadoPor,sl.fechaGeneracion,sl.idEstado,sl.observaciones,'APROBADO' AS estadoSalida
                        FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                    'Reposicion aplicada al saldo disponible de las tiendas.',@UsuarioId,@Ahora,@IpOrigen
                FROM finanzas.LiquidacionSalidaLote sl WHERE sl.idLiquidacionSalidaLote=@IdLote;

                SELECT c.idCheque,c.saldoActual FROM finanzas.Cheque c JOIN @Abonos a ON a.idCheque=c.idCheque ORDER BY c.idCheque;
                """, parametros, transaccion, cancellationToken: ct))).AsList();
        }
        catch (SqlException ex) when (ex.Number is >= 51051 and <= 51055)
        {
            throw new SalidaLoteInvalidaException(ex.Message);
        }
    }
}
