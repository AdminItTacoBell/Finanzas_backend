using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class IndicadoresFinanzasSql(IFinanceDbConnectionFactory conexiones) : IIndicadoresFinanzas
{
    public async Task<IndicadoresOperativosFinanzas> ConsultarAsync(CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var hoy = DateTime.UtcNow.AddHours(-6).Date;
        return await conexion.QuerySingleAsync<IndicadoresOperativosFinanzas>(new CommandDefinition("""
            WITH Tipos AS (
                SELECT l.idEstadoActual,t.codigo
                FROM finanzas.Liquidacion l LEFT JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
                WHERE l.idEstadoActual IN (1001,1003,1004)
            )
            SELECT COUNT(CASE WHEN idEstadoActual=1001 THEN 1 END) AS liquidaciones,
                (SELECT COUNT(*) FROM finanzas.CierreCheque WHERE validadoPor IS NULL AND fechaEnvio IS NOT NULL) AS cierresCheque,
                (SELECT COUNT(*) FROM finanzas.IntegracionContableLote WHERE detalleError IS NOT NULL) AS cargasContables,
                (SELECT COUNT(*) FROM finanzas.Cheque WHERE idEstado=1203
                    OR COALESCE(fechaLimiteRegistro,fechaVencimiento) BETWEEN @Hoy AND @Limite) AS cheques,
                (SELECT COUNT(*) FROM finanzas.CierreCheque c
                    JOIN finanzas.Cheque ch ON ch.idCheque=c.idCheque
                    JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=ch.idTipoLiquidacion
                    WHERE c.validadoPor IS NULL AND c.fechaEnvio IS NOT NULL AND t.codigo='VIATICO_BODEGA') AS bodegaCierres,
                COUNT(CASE WHEN codigo='CAJA_CHICA_RESTAURANTE' AND idEstadoActual=1001 THEN 1 END) AS cajaRevision,
                COUNT(CASE WHEN codigo='CAJA_CHICA_RESTAURANTE' AND idEstadoActual IN (1003,1004) THEN 1 END) AS cajaValidacion,
                COUNT(CASE WHEN codigo IN ('VIATICO_OFICINA','VIATICO_EMPLEADO','CAJA_CHICA_CAR') AND idEstadoActual=1001 THEN 1 END) AS oficinaRevision,
                COUNT(CASE WHEN codigo IN ('VIATICO_OFICINA','VIATICO_EMPLEADO','CAJA_CHICA_CAR') AND idEstadoActual IN (1003,1004) THEN 1 END) AS oficinaValidacion,
                (SELECT COUNT(*) FROM finanzas.LiquidacionReintegro WHERE idEstado=1330) AS oficinaReintegros
            FROM Tipos;
            """, new { Hoy = hoy, Limite = hoy.AddDays(3) }, cancellationToken: ct));
    }

    public async Task<IReadOnlyDictionary<string, int>> PendientesRecordatoriosAsync(CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var filas = await conexion.QueryAsync<PendienteRecordatorio>(new CommandDefinition("""
            SELECT UPPER(t.codigo) AS codigo, COUNT(l.idLiquidacion) AS pendientes
            FROM finanzas.TipoLiquidacion t
            LEFT JOIN finanzas.Liquidacion l ON l.idTipoLiquidacion=t.idTipoLiquidacion AND (
                (t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idEstadoActual IN (1000,1001))
                OR (t.codigo='VIATICO_BODEGA' AND l.idEstadoActual=1000)
                OR (t.codigo='VIATICO_OFICINA' AND l.idEstadoActual=1001)
            )
            WHERE t.codigo IN ('CAJA_CHICA_RESTAURANTE','VIATICO_BODEGA','VIATICO_OFICINA')
            GROUP BY t.codigo;
            """, cancellationToken: ct));
        return filas.ToDictionary(x => x.Codigo, x => x.Pendientes, StringComparer.OrdinalIgnoreCase);
    }

    private sealed record PendienteRecordatorio(string Codigo, int Pendientes);
}
