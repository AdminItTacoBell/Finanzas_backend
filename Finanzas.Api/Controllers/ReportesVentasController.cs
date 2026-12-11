using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/reportes")]
public sealed class ReportesVentasController(IReportesVentas reportes, ErpRestaurantesAutorizados alcance) : ControllerBase
{
    internal const string PermisoDepositos = "finanzas.reportes-ventas.depositos.ver";
    internal const string PermisoTotales = "finanzas.reportes-ventas.ventas-totales.ver";
    internal const string PermisoEfectivo = "finanzas.reportes-ventas.ventas-efectivo.ver";
    internal const string PermisoTarjeta = "finanzas.reportes-ventas.ventas-tarjeta-credito.ver";
    internal const string PermisoConsolidado = "finanzas.reportes-ventas.sobre-consolidado.ver";
    internal const string PermisoVoucher = "finanzas.reportes-ventas.ventas-voucher.ver";
    private static readonly DateTime PrimeraFechaSql = new(1753, 1, 1);

    [HttpGet("ventas-totales")]
    [Authorize(Policy = PermisoTotales)]
    public Task<ActionResult<ApiResponse<ReporteVentasTotales>>> VentasTotales(
        [FromQuery] ConsultaDia consulta, CancellationToken ct) =>
        ConsultarDiaAsync(consulta, reportes.ConsultarTotalesAsync, (fecha, filas) =>
            new ReporteVentasTotales(fecha, filas.Count, filas.Sum(fila => fila.TotalFacturas),
                filas.Sum(fila => fila.MontoDescuento), filas.Sum(fila => fila.VentaTotal), filas), ct);

    [HttpGet("ventas-efectivo")]
    [Authorize(Policy = PermisoEfectivo)]
    public Task<ActionResult<ApiResponse<ReporteVentasEfectivo>>> VentasEfectivo(
        [FromQuery] ConsultaDia consulta, CancellationToken ct) =>
        ConsultarDiaAsync(consulta, reportes.ConsultarVentasEfectivoAsync, (fecha, filas) =>
            new ReporteVentasEfectivo(fecha, filas.Count, filas.Sum(fila => fila.VentaEfectivo),
                filas.Sum(fila => fila.TotalDepositos), filas.Sum(fila => fila.Diferencia), filas), ct);

    [HttpGet("ventas-tarjeta")]
    [Authorize(Policy = PermisoTarjeta)]
    public Task<ActionResult<ApiResponse<ReporteVentasTarjeta>>> VentasTarjeta(
        [FromQuery] ConsultaDia consulta, CancellationToken ct) =>
        ConsultarDiaAsync(consulta, reportes.ConsultarTarjetaAsync, (fecha, filas) =>
            new ReporteVentasTarjeta(fecha, filas.Select(fila => fila.IdRestaurante).Distinct().Count(),
                filas.Sum(fila => fila.TotalTransacciones), filas.Sum(fila => fila.VentaTotal), filas), ct);

    [HttpGet("ventas-tarjeta-credito")]
    [Authorize(Policy = PermisoTarjeta)]
    public Task<ActionResult<ApiResponse<ReporteVentasTarjetaCredito>>> VentasTarjetaCredito(
        [FromQuery] ConsultaRango consulta, CancellationToken ct) =>
        ConsultarRangoAsync(consulta, reportes.ConsultarTarjetaCreditoAsync, (desde, hasta, filas) =>
            new ReporteVentasTarjetaCredito(desde, hasta, filas.Select(fila => fila.IdRestaurante).Distinct().Count(),
                filas.Sum(fila => fila.TotalTransacciones), filas.Sum(fila => fila.VentaTotal), filas), ct);

    [HttpGet("ventas-voucher")]
    [Authorize(Policy = PermisoVoucher)]
    public Task<ActionResult<ApiResponse<ReporteVentasVoucher>>> VentasVoucher(
        [FromQuery] ConsultaRango consulta, CancellationToken ct) =>
        ConsultarRangoAsync(consulta, reportes.ConsultarVoucherAsync, (desde, hasta, filas) =>
            new ReporteVentasVoucher(desde, hasta, filas.Select(fila => fila.IdRestaurante).Distinct().Count(),
                filas.Count, filas.Sum(fila => fila.Monto), filas), ct, maximoDias: 31);

    [HttpGet("sobre-consolidado")]
    [Authorize(Policy = PermisoConsolidado)]
    public Task<ActionResult<ApiResponse<ReporteSobreConsolidado>>> SobreConsolidado(
        [FromQuery] DateTime? fechaInicio, [FromQuery] DateTime? fechaFin, [FromQuery] int? idPais, CancellationToken ct) =>
        ConsultarRangoAsync(new ConsultaRango(fechaInicio, fechaFin, idPais, null), reportes.ConsultarSobreConsolidadoAsync,
            (desde, hasta, filas) => new ReporteSobreConsolidado(desde, hasta, filas.Count,
                filas.Sum(fila => fila.TotalTransacciones), filas.Sum(fila => fila.VentaBruta),
                filas.Sum(fila => fila.Free), filas.Sum(fila => fila.DescuentoEmpleado),
                filas.Sum(fila => fila.VentaTotal), filas.Sum(fila => fila.Visanet), filas.Sum(fila => fila.Credomatic),
                filas.Sum(fila => fila.Uber), filas.Sum(fila => fila.Peya), filas.Sum(fila => fila.PeyaCourier),
                filas.Sum(fila => fila.Delivery), filas), ct);

    [HttpGet("depositos")]
    [Authorize(Policy = PermisoDepositos)]
    public Task<ActionResult<ApiResponse<ReporteDepositos>>> Depositos(
        [FromQuery] ConsultaRango consulta, CancellationToken ct) =>
        ConsultarRangoAsync(consulta, reportes.ConsultarDepositosAsync, (desde, hasta, filas) =>
            new ReporteDepositos(desde, hasta, filas.Select(fila => fila.IdRestaurante).Distinct().Count(),
                filas.Count, filas.Sum(fila => fila.MontoBoleta), filas), ct);

    private async Task<ActionResult<ApiResponse<TReporte>>> ConsultarDiaAsync<TFila, TReporte>(
        ConsultaDia consulta, Func<DateOnly, IReadOnlyCollection<int>, CancellationToken, Task<IReadOnlyList<TFila>>> leer,
        Func<DateTime, IReadOnlyList<TFila>, TReporte> resumir, CancellationToken ct)
    {
        if (consulta.Fecha?.Date is not { } fecha || !FechaValida(fecha))
            return BadRequest(ApiResponse<TReporte>.Fail("Selecciona un día válido para generar el reporte."));

        var tiendas = await alcance.ObtenerAsync(consulta.IdPais, Request.Headers.Authorization.ToString(), ct);
        var filas = await leer(DateOnly.FromDateTime(fecha), FiltrarTiendas(tiendas, consulta.IdRestaurante), ct);
        return Ok(ApiResponse<TReporte>.Ok(resumir(fecha, filas)));
    }

    private async Task<ActionResult<ApiResponse<TReporte>>> ConsultarRangoAsync<TFila, TReporte>(
        ConsultaRango consulta, Func<DateOnly, DateOnly, IReadOnlyCollection<int>, CancellationToken, Task<IReadOnlyList<TFila>>> leer,
        Func<DateTime, DateTime, IReadOnlyList<TFila>, TReporte> resumir, CancellationToken ct, int? maximoDias = null)
    {
        if (consulta.FechaInicio?.Date is not { } desde || consulta.FechaFin?.Date is not { } hasta ||
            !FechaValida(desde) || !FechaValida(hasta) || desde > hasta)
            return BadRequest(ApiResponse<TReporte>.Fail("Selecciona una fecha inicial y una fecha final válidas."));

        if (maximoDias is { } limite && (hasta - desde).Days >= limite)
            return BadRequest(ApiResponse<TReporte>.Fail($"El rango máximo para este reporte es de {limite} días."));

        var tiendas = await alcance.ObtenerAsync(consulta.IdPais, Request.Headers.Authorization.ToString(), ct);
        var filas = await leer(DateOnly.FromDateTime(desde), DateOnly.FromDateTime(hasta),
            FiltrarTiendas(tiendas, consulta.IdRestaurante), ct);
        return Ok(ApiResponse<TReporte>.Ok(resumir(desde, hasta, filas)));
    }

    internal static bool FechaValida(DateTime fecha) => fecha.Date >= PrimeraFechaSql && fecha.Date < DateTime.MaxValue.Date;

    internal static int[] FiltrarTiendas(int[] permitidas, int[]? solicitadas) =>
        solicitadas is { Length: > 0 } ? permitidas.Intersect(solicitadas).ToArray() : permitidas;

    public sealed record ConsultaDia(DateTime? Fecha, int? IdPais, int[]? IdRestaurante);
    public sealed record ConsultaRango(DateTime? FechaInicio, DateTime? FechaFin, int? IdPais, int[]? IdRestaurante);
}
