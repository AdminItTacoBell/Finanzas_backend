using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed partial class ReportesVentasSql(
    IFinanceDbConnectionFactory conexiones,
    ErpInternalApiClient administracion) : IReportesVentas, ISincronizacionInventario, IResumenVentasInventario,
        IConciliacionInventarioDetalle
{
    private static readonly string[] CatalogosPos = ["restaurantes", "estadosFactura", "tiposPago"];

    public async Task<IReadOnlyList<DepositoReporteFila>> ConsultarDepositosAsync(
        DateOnly desde,
        DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken)
    {
        var parametros = ParametrosRango(desde, hasta);
        var filas = await ConsultarAsync<FilaDepositoSql>("finanzas.GetReporteDepositos", "depositos", "ReferenciasDepositosJson",
            ["restaurantes", "bancos"], parametros, idsRestaurante, cancellationToken);

        return filas.Select(fila => new DepositoReporteFila(
            fila.IdDeposito, fila.IdRestaurante, fila.CodigoRestaurante, fila.NombreRestaurante, fila.Fecha,
            fila.NoBoleta, fila.MontoBoleta, fila.NoBolsa, fila.NoVoucher, fila.Banco,
            fila.HoraCorteRetiro?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).ToArray();
    }

    public Task<IReadOnlyList<VentaEfectivoReporteFila>> ConsultarVentasEfectivoAsync(
        DateOnly fecha, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        return ConsultarPosAsync<VentaEfectivoReporteFila>("GetReporteVentasEfectivoApi", ParametrosDia(fecha), idsRestaurante, cancellationToken);
    }

    public Task<IReadOnlyList<VentaTotalReporteFila>> ConsultarTotalesAsync(DateOnly fecha,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken) =>
        ConsultarPosAsync<VentaTotalReporteFila>("GetReporteVentasTotalesApi", ParametrosDia(fecha), idsRestaurante, cancellationToken);

    public Task<IReadOnlyList<VentaTarjetaReporteFila>> ConsultarTarjetaAsync(DateOnly fecha,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken) =>
        ConsultarPosAsync<VentaTarjetaReporteFila>("GetReporteVentasTarjetaApi", ParametrosDia(fecha), idsRestaurante, cancellationToken);

    public Task<IReadOnlyList<VentaTarjetaReporteFila>> ConsultarTarjetaCreditoAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken) =>
        ConsultarPosAsync<VentaTarjetaReporteFila>("GetReporteVentasTarjetaCreditoApi", ParametrosRango(desde, hasta), idsRestaurante, cancellationToken);

    public Task<IReadOnlyList<ResumenVentasInventarioFila>> ConsultarResumenInventarioAsync(
        DateOnly desde, DateOnly hasta, int idPais, IReadOnlyCollection<int> idsRestaurante, CancellationToken ct)
    {
        var parametros = ParametrosRango(desde, hasta);
        parametros.Add("idPais", idPais, DbType.Int32);
        return ConsultarAsync<ResumenVentasInventarioFila>("finanzas.GetReporteResumenVentasInventarioApi",
            $"catalogo-recepcion-pos?idPais={idPais.ToString(CultureInfo.InvariantCulture)}", "ReferenciasVentasJson",
            ["restaurantes", "estadosFactura"], parametros, idsRestaurante, ct);
    }

    public async Task<IReadOnlyList<VentaVoucherReporteFila>> ConsultarVoucherAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        var filas = await ConsultarAsync<VentaVoucherReporteFila>("finanzas.GetReporteVentasVoucherApi", "voucher",
            "ReferenciasVentasJson", [.. CatalogosPos, "puntosVenta"], ParametrosRango(desde, hasta), idsRestaurante, cancellationToken);
        return filas.Select(fila => fila.NombreRestaurante is null
            ? fila with { NombreRestaurante = $"TB{fila.CodigoRestaurante:D2}" }
            : fila).ToArray();
    }

    public Task<IReadOnlyList<SobreConsolidadoReporteFila>> ConsultarSobreConsolidadoAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken) =>
        ConsultarPosAsync<SobreConsolidadoReporteFila>("GetReporteSobreConsolidadoApi", ParametrosRango(desde, hasta), idsRestaurante, cancellationToken);

    private Task<IReadOnlyList<T>> ConsultarPosAsync<T>(string procedimiento, DynamicParameters parametros,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken) =>
        ConsultarAsync<T>($"finanzas.{procedimiento}", "ventas-efectivo", "ReferenciasVentasJson",
            CatalogosPos, parametros, idsRestaurante, cancellationToken);

    private static DynamicParameters ParametrosDia(DateOnly fecha)
    {
        var parametros = new DynamicParameters();
        parametros.Add("fecha", fecha.ToDateTime(TimeOnly.MinValue), DbType.Date);
        return parametros;
    }

    private static DynamicParameters ParametrosRango(DateOnly desde, DateOnly hasta)
    {
        var parametros = new DynamicParameters();
        parametros.Add("fechaInicio", desde.ToDateTime(TimeOnly.MinValue), DbType.Date);
        parametros.Add("fechaFin", hasta.ToDateTime(TimeOnly.MinValue), DbType.Date);
        return parametros;
    }

    private async Task<IReadOnlyList<T>> ConsultarAsync<T>(
        string procedimiento, string referenciasRuta, string parametroReferencias, string[] catalogos,
        DynamicParameters parametros, IReadOnlyCollection<int>? idsRestaurante, CancellationToken cancellationToken)
    {
        var ids = idsRestaurante?.Where(id => id > 0).Distinct().ToArray();
        if (ids is { Length: 0 })
            return [];

        var referencias = await administracion.GetAsync<JsonObject>(
            $"api/internal/finanzas/{referenciasRuta}", cancellationToken);
        if (referencias is null || catalogos.Any(catalogo => referencias[catalogo] is not JsonArray))
            throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del reporte.");

        parametros.Add("idsRestaurante", ids is null ? null : string.Join(",", ids), DbType.String, size: -1);
        parametros.Add(parametroReferencias, referencias.ToJsonString(), DbType.String, size: -1);

        await using var conexion = conexiones.CreateConnection();
        try
        {
            var filas = await conexion.QueryAsync<T>(new CommandDefinition(
                procedimiento, parametros, commandType: CommandType.StoredProcedure,
                commandTimeout: 180, cancellationToken: cancellationToken));
            return filas.AsList();
        }
        catch (SqlException ex) when (ex.Number == 2812)
        {
            throw new ExternalServiceUnavailableException(
                "El reporte no está disponible. Contacta a soporte si el problema continúa.", ex);
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            throw new ExternalServiceUnavailableException(
                "El reporte tardó demasiado. Reduce el rango de fechas e intenta de nuevo.", ex);
        }
    }

    private sealed record FilaDepositoSql(
        int IdDeposito, int IdRestaurante, int CodigoRestaurante, string NombreRestaurante, DateTime Fecha,
        string NoBoleta, decimal MontoBoleta, string NoBolsa, string NoVoucher, string Banco, DateTime? HoraCorteRetiro);
}
