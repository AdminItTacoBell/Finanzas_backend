using Finanzas.Application.Reportes;

namespace Finanzas.Infrastructure.Reportes;

internal sealed partial class ReportesVentasSql
{
    public async Task<IReadOnlyList<SincronizacionInventarioFila>> ConsultarSincronizacionAsync(
        DateOnly desde, DateOnly hasta, IReadOnlyCollection<int>? idsRestaurante, CancellationToken ct)
    {
        var filas = await ConsultarAsync<FilaSincronizacionSql>("finanzas.GetReporteSincronizacionInventarioApi",
            "ventas-efectivo", "ReferenciasVentasJson", ["restaurantes", "estadosFactura"],
            ParametrosRango(desde, hasta), idsRestaurante, ct);

        return filas.Select(fila => fila.AlContrato()).ToArray();
    }

    private sealed record FilaSincronizacionSql(
        DateTime Fecha, int IdRestaurante, int? CodigoRestaurante, string NombreRestaurante,
        long FacturasBellConnect, decimal MontoBellConnect, long FacturasSyncVigentes,
        long PayloadsSinMonto, long MontosPayloadDistintos, decimal? MontoSyncProcesado,
        long AnuladasBellConnect, long SinDescarga, long AnuladasSinAnulacion, long AnuladasProcesadas,
        long DescargasRegistradas, long DescargasProcesadas, long DescargasPendientes, long DescargasEnProceso,
        long DescargasConError, long AnulacionesRegistradas, long AnulacionesProcesadas, long AnulacionesPendientes,
        long AnulacionesEnProceso, long AnulacionesConError)
    {
        public SincronizacionInventarioFila AlContrato() => new(Fecha, IdRestaurante, CodigoRestaurante, NombreRestaurante,
            new SincronizacionInventarioConteos(FacturasBellConnect, AnuladasBellConnect, SinDescarga, AnuladasSinAnulacion,
                AnuladasProcesadas, DescargasRegistradas, DescargasProcesadas, DescargasPendientes, DescargasEnProceso,
                DescargasConError, AnulacionesRegistradas, AnulacionesProcesadas, AnulacionesPendientes, AnulacionesEnProceso,
                AnulacionesConError))
        {
            MontoBellConnect = MontoBellConnect,
            MontoSyncProcesado = MontoSyncProcesado,
            FacturasSyncVigentes = FacturasSyncVigentes,
            PayloadsSinMonto = PayloadsSinMonto,
            MontosPayloadDistintos = MontosPayloadDistintos,
        };
    }
}
