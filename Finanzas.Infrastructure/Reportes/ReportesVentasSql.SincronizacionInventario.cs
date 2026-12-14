using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed partial class ReportesVentasSql
{
    private static readonly JsonSerializerOptions ReferenciasSincronizacionJson = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ConciliacionFacturaDetalle>> ConsultarDetalleAsync(
        ConsultaConciliacionInventario consulta, CancellationToken ct)
    {
        var parametros = new DynamicParameters();
        parametros.Add("idRestaurante", consulta.IdRestaurante, DbType.Int32);
        parametros.Add("fecha", consulta.Fecha.Date, DbType.Date);
        parametros.Add("referencias", JsonSerializer.Serialize(consulta.Referencias ?? [], ReferenciasSincronizacionJson),
            DbType.String, size: -1);

        await using var conexion = conexiones.CreateConnection();
        try
        {
            var filas = await conexion.QueryAsync<FilaDetalleSincronizacionSql>(new CommandDefinition(
                "finanzas.GetConciliacionInventarioFacturas", parametros, commandType: CommandType.StoredProcedure,
                commandTimeout: 180, cancellationToken: ct));
            return filas.Select(fila => new ConciliacionFacturaDetalle(fila.IdFactura, fila.IdRestaurante,
                fila.NoFactura, fila.Serie ?? "", fila.Fecha, fila.BussinesDay, fila.MontoTotal,
                fila.Estado, fila.Anulada, fila.VersionOrigen, fila.OperacionesJson ?? "[]")).ToArray();
        }
        catch (SqlException ex) when (ex.Number is 2812 or -2)
        {
            throw new ExternalServiceUnavailableException(
                "El detalle de sincronización de Inventario no está disponible temporalmente.", ex);
        }
    }

    public async Task<IReadOnlyList<SincronizacionInventarioFila>> ConsultarSincronizacionAsync(
        DateOnly desde, DateOnly hasta, IReadOnlyCollection<int>? idsRestaurante, CancellationToken ct)
    {
        var filas = await ConsultarAsync<FilaSincronizacionSql>("finanzas.GetReporteSincronizacionInventarioApi",
            "ventas-efectivo", "ReferenciasVentasJson", ["restaurantes", "estadosFactura"],
            ParametrosRango(desde, hasta), idsRestaurante, ct);

        return filas.Select(fila => fila.AlContrato()).ToArray();
    }

    private sealed class FilaDetalleSincronizacionSql
    {
        public long IdFactura { get; init; }
        public int IdRestaurante { get; init; }
        public string NoFactura { get; init; } = "";
        public string? Serie { get; init; }
        public DateTime? Fecha { get; init; }
        public DateTime? BussinesDay { get; init; }
        public decimal MontoTotal { get; init; }
        public bool Estado { get; init; }
        public bool Anulada { get; init; }
        public string VersionOrigen { get; init; } = "";
        public string? OperacionesJson { get; init; }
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
