using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/reportes")]
public sealed class ReportesInternalController(IReportesVentas reportes) : ControllerBase
{
    private static readonly DateOnly PrimeraFechaSql = new(1753, 1, 1);

    [HttpPost("resumen-ventas-inventario")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ResumenVentasInventarioFila>>>> ConsultarResumenInventario(
        [FromBody] ConsultaResumenInventario entrada, [FromServices] IResumenVentasInventario resumen, CancellationToken ct)
    {
        if (entrada.Desde < PrimeraFechaSql || entrada.Hasta < entrada.Desde || entrada.Hasta == DateOnly.MaxValue
            || entrada.IdPais <= 0 || entrada.IdsRestaurante is not { Length: > 0 } || !AlcanceValido(entrada.IdsRestaurante))
            return BadRequest(ApiResponse<object>.Fail("Indica fechas, país y restaurantes válidos."));

        try
        {
            var datos = await resumen.ConsultarResumenInventarioAsync(
                entrada.Desde, entrada.Hasta, entrada.IdPais, entrada.IdsRestaurante, ct);
            return Ok(ApiResponse<IReadOnlyList<ResumenVentasInventarioFila>>.Ok(datos));
        }
        catch (SqlException ex) when (ex.Number is >= 52160 and <= 52165)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    public sealed record ConsultaResumenInventario(DateOnly Desde, DateOnly Hasta, int IdPais, int[] IdsRestaurante);

    [HttpPost("depositos")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<DepositoReporteFila>>>> ConsultarDepositos(
        [FromBody] ConsultaRango entrada, CancellationToken cancellationToken) =>
        ConsultarRangoAsync(entrada, reportes.ConsultarDepositosAsync, cancellationToken);

    [HttpPost("ventas-tarjeta-credito")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<VentaTarjetaReporteFila>>>> ConsultarTarjetaCredito(
        [FromBody] ConsultaRango entrada, CancellationToken cancellationToken) =>
        ConsultarRangoAsync(entrada, reportes.ConsultarTarjetaCreditoAsync, cancellationToken);

    [HttpPost("ventas-voucher")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<VentaVoucherReporteFila>>>> ConsultarVoucher(
        [FromBody] ConsultaRango entrada, CancellationToken cancellationToken) =>
        ConsultarRangoAsync(entrada, reportes.ConsultarVoucherAsync, cancellationToken);

    [HttpPost("sobre-consolidado")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<SobreConsolidadoReporteFila>>>> ConsultarSobreConsolidado(
        [FromBody] ConsultaRango entrada, CancellationToken cancellationToken) =>
        ConsultarRangoAsync(entrada, reportes.ConsultarSobreConsolidadoAsync, cancellationToken);

    private async Task<ActionResult<ApiResponse<IReadOnlyList<T>>>> ConsultarRangoAsync<T>(
        ConsultaRango entrada, Func<DateOnly, DateOnly, IReadOnlyCollection<int>, CancellationToken, Task<IReadOnlyList<T>>> consultar,
        CancellationToken cancellationToken)
    {
        if (entrada.Desde < PrimeraFechaSql || entrada.Hasta < entrada.Desde || entrada.Hasta == DateOnly.MaxValue)
            return BadRequest(ApiResponse<object>.Fail("El rango de fechas no es válido."));

        if (!AlcanceValido(entrada.IdsRestaurante))
            return BadRequest(ApiResponse<object>.Fail("El alcance de restaurantes no es válido."));

        var filas = await consultar(entrada.Desde, entrada.Hasta, entrada.IdsRestaurante, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<T>>.Ok(filas));
    }

    [HttpPost("ventas-efectivo")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<VentaEfectivoReporteFila>>>> ConsultarVentasEfectivo(
        [FromBody] ConsultaDia entrada, CancellationToken cancellationToken) =>
        ConsultarDiaAsync(entrada, reportes.ConsultarVentasEfectivoAsync, cancellationToken);

    [HttpPost("ventas-totales")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<VentaTotalReporteFila>>>> ConsultarTotales(
        [FromBody] ConsultaDia entrada, CancellationToken cancellationToken) =>
        ConsultarDiaAsync(entrada, reportes.ConsultarTotalesAsync, cancellationToken);

    [HttpPost("ventas-tarjeta")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<VentaTarjetaReporteFila>>>> ConsultarTarjeta(
        [FromBody] ConsultaDia entrada, CancellationToken cancellationToken) =>
        ConsultarDiaAsync(entrada, reportes.ConsultarTarjetaAsync, cancellationToken);

    private async Task<ActionResult<ApiResponse<IReadOnlyList<T>>>> ConsultarDiaAsync<T>(
        ConsultaDia entrada, Func<DateOnly, IReadOnlyCollection<int>, CancellationToken, Task<IReadOnlyList<T>>> consultar,
        CancellationToken cancellationToken)
    {
        if (entrada.Fecha < PrimeraFechaSql || entrada.Fecha == DateOnly.MaxValue)
            return BadRequest(ApiResponse<object>.Fail("La fecha no es válida."));

        if (!AlcanceValido(entrada.IdsRestaurante))
            return BadRequest(ApiResponse<object>.Fail("El alcance de restaurantes no es válido."));

        var filas = await consultar(entrada.Fecha, entrada.IdsRestaurante, cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<T>>.Ok(filas));
    }

    private static bool AlcanceValido(int[]? ids) => ids is not null && ids.All(id => id > 0);

    public sealed record ConsultaRango(DateOnly Desde, DateOnly Hasta, int[] IdsRestaurante);
    public sealed record ConsultaDia(DateOnly Fecha, int[] IdsRestaurante);
}
