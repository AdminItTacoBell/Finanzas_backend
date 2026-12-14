using System.Data;
using System.Data.Common;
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
        var filas = await ConsultarSincronizacionSqlAsync<FilaDetalleSincronizacionSql>(conexion,
            "finanzas.GetConciliacionInventarioFacturas", parametros, ct);
        return filas.Select(fila => new ConciliacionFacturaDetalle(fila.IdFactura, fila.IdRestaurante,
            fila.NoFactura, fila.Serie ?? "", fila.Fecha, fila.BussinesDay, fila.MontoTotal,
            fila.Estado, fila.Anulada, fila.VersionOrigen, fila.OperacionesJson ?? "[]")).ToArray();
    }

    public async Task<IReadOnlyList<ConciliacionReparacionResultado>> RepararAsync(
        ConciliacionRepararRequest solicitud, int idUsuario, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct)
    {
        var resultados = new List<ConciliacionReparacionResultado>(solicitud.Facturas.Count);
        await using var conexion = conexiones.CreateConnection();
        foreach (var factura in solicitud.Facturas)
        {
            var parametros = ParametrosSolicitud(solicitud.SolicitudId, idsPermitidos);
            parametros.Add("idFactura", factura.IdFactura, DbType.Int64);
            parametros.Add("versionEsperada", factura.VersionEsperada, DbType.AnsiString, size: 64);
            parametros.Add("usuario", idUsuario, DbType.Int32);
            parametros.Add("motivo", solicitud.Motivo, DbType.String, size: 500);
            try
            {
                var filas = await ConsultarSincronizacionSqlAsync<FilaReparacionSql>(conexion,
                    "finanzas.SolicitarConciliacionInventarioReparacion", parametros, ct);
                resultados.AddRange(filas.Select(fila => fila.AlContrato()));
            }
            catch (SqlException ex) when (ex.Number is 52102 or 52103 or 52104 or 52105 or 52106 or 52107 or 52110)
            {
                resultados.Add(new(null, factura.IdFactura, null, null, "RECHAZADO", ex.Message));
            }
        }

        return resultados;
    }

    public async Task<IReadOnlyList<ConciliacionReparacionResultado>> ConsultarReparacionesAsync(
        Guid solicitudId, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var filas = await ConsultarSincronizacionSqlAsync<FilaReparacionSql>(conexion,
            "finanzas.GetConciliacionInventarioReparaciones", ParametrosSolicitud(solicitudId, idsPermitidos), ct);
        return filas.Select(fila => fila.AlContrato()).ToArray();
    }

    private static DynamicParameters ParametrosSolicitud(Guid solicitudId, IReadOnlyCollection<int> idsPermitidos)
    {
        var parametros = new DynamicParameters();
        parametros.Add("solicitudId", solicitudId, DbType.Guid);
        parametros.Add("idsPermitidos", string.Join(",", idsPermitidos), DbType.String, size: -1);
        return parametros;
    }

    private static async Task<IEnumerable<T>> ConsultarSincronizacionSqlAsync<T>(DbConnection conexion,
        string procedimiento, DynamicParameters parametros, CancellationToken ct)
    {
        try
        {
            return await conexion.QueryAsync<T>(new CommandDefinition(
                procedimiento, parametros, commandType: CommandType.StoredProcedure,
                commandTimeout: 180, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2812 or -2)
        {
            throw new ExternalServiceUnavailableException(
                "El servicio de sincronización de Inventario no está disponible temporalmente.", ex);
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

    private sealed class FilaReparacionSql
    {
        public long IdReparacion { get; init; }
        public long IdFactura { get; init; }
        public long? IdFacturaInventarioSync { get; init; }
        public string? Operacion { get; init; }
        public string Estado { get; init; } = "";
        public string? UltimoError { get; init; }

        public ConciliacionReparacionResultado AlContrato() =>
            new(IdReparacion, IdFactura, IdFacturaInventarioSync, Operacion, Estado, UltimoError);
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
