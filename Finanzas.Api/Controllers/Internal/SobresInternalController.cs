using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/sobres")]
public sealed class SobresInternalController(IReportesSobres reportes) : ControllerBase
{
    [HttpPost("catalogo")]
    public async Task<ActionResult<ApiResponse<ReporteSobreCatalogoResponse>>> Catalogo(
        ConsultaCatalogo entrada, CancellationToken cancellationToken)
    {
        if (!AlcanceValido(entrada.IdsRestaurante) || entrada.Desde < new DateOnly(1753, 1, 1) ||
            entrada.Hasta < entrada.Desde || entrada.Hasta == DateOnly.MaxValue)
            return BadRequest(ApiResponse<ReporteSobreCatalogoResponse>.Fail("El rango o el alcance de restaurantes no es válido."));

        var catalogo = await reportes.GetSobresCatalogoAsync(entrada.Desde.ToDateTime(TimeOnly.MinValue),
            entrada.Hasta.ToDateTime(TimeOnly.MinValue), entrada.Page, entrada.PageSize,
            entrada.IdsRestaurante, entrada.TiposAlerta, cancellationToken, entrada.CargarTodos);
        return Ok(ApiResponse<ReporteSobreCatalogoResponse>.Ok(catalogo));
    }

    [HttpPost("detalle")]
    public Task<ActionResult<ApiResponse<ReporteSobreResponse>>> Detalle(ConsultaCierre entrada, CancellationToken cancellationToken) =>
        ConsultarCierreAsync(entrada, () => reportes.GetSobreAsync(entrada.IdCierreRestaurante,
            entrada.CodigoCajero, entrada.IdsRestaurante, cancellationToken));

    [HttpPost("descuadre")]
    public Task<ActionResult<ApiResponse<ReporteSobreDescuadreResponse>>> Descuadre(ConsultaCierre entrada, CancellationToken cancellationToken) =>
        ConsultarCierreAsync(entrada, () => reportes.GetSobreDescuadreAsync(entrada.IdCierreRestaurante,
            entrada.IdsRestaurante, cancellationToken));

    [HttpPost("puntos-venta")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse>>>> PuntosVenta(
        ConsultaCierre entrada, CancellationToken cancellationToken) =>
        ConsultarCierreAsync(entrada, () => reportes.GetSobrePuntosVentaFiltroAsync(entrada.IdCierreRestaurante,
            entrada.IdsRestaurante, cancellationToken));

    private async Task<ActionResult<ApiResponse<T>>> ConsultarCierreAsync<T>(ConsultaCierre entrada, Func<Task<T>> consultar)
    {
        if (!AlcanceValido(entrada.IdsRestaurante) || entrada.IdCierreRestaurante <= 0)
            return BadRequest(ApiResponse<T>.Fail("El cierre o el alcance de restaurantes no es válido."));

        try
        {
            return Ok(ApiResponse<T>.Ok(await consultar()));
        }
        catch (SobreNoDisponibleException error)
        {
            return BadRequest(ApiResponse<T>.Fail(error.Message));
        }
    }

    private static bool AlcanceValido(int[]? ids) => ids is not null && ids.All(id => id > 0);

    public sealed record ConsultaCatalogo(DateOnly Desde, DateOnly Hasta, int Page, int PageSize,
        int[] IdsRestaurante, string[]? TiposAlerta, bool CargarTodos);

    public sealed record ConsultaCierre(int IdCierreRestaurante, int? CodigoCajero, int[] IdsRestaurante);
}
