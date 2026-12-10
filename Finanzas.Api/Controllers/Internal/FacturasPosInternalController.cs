using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/facturas-pos")]
public sealed class FacturasPosInternalController(IFacturasPos facturas) : ControllerBase
{
    [HttpPost("catalogo")]
    public async Task<ActionResult<ApiResponse<PaginaFacturasPos>>> Catalogo(ConsultaFacturasPos consulta, CancellationToken ct)
    {
        if (!IdsValidos(consulta.IdsRestaurante) || !IdsValidos(consulta.IdsPuntoVenta) || !IdsValidos(consulta.IdsTipoPago) ||
            consulta.Page < 1 || consulta.PageSize is < 1 or > 100 || (long)(consulta.Page - 1) * consulta.PageSize > int.MaxValue ||
            consulta.FechaDesde < new DateOnly(1753, 1, 1) || consulta.FechaHasta < new DateOnly(1753, 1, 1) ||
            consulta.FechaDesde > consulta.FechaHasta || consulta.FechaHasta == DateOnly.MaxValue)
            return BadRequest(ApiResponse<PaginaFacturasPos>.Fail("Los filtros de la consulta no son válidos."));

        return Ok(ApiResponse<PaginaFacturasPos>.Ok(await facturas.ObtenerPaginaAsync(consulta, ct)));
    }

    [HttpPost("encabezado")]
    public async Task<ActionResult<ApiResponse<FacturaResponse>>> Encabezado(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (!ConsultaValida(consulta)) return BadRequest();
        var factura = await facturas.ObtenerEncabezadoAsync(consulta, ct);
        return factura is null ? NotFound() : Ok(ApiResponse<FacturaResponse>.Ok(factura));
    }

    [HttpPost("detalle")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaDetalleResponse>>>> Detalle(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (!ConsultaValida(consulta)) return BadRequest();
        return Ok(ApiResponse<IReadOnlyList<FacturaDetalleResponse>>.Ok(await facturas.ObtenerDetalleAsync(consulta, ct)));
    }

    [HttpPost("pagos")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaPagoResponse>>>> Pagos(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (!ConsultaValida(consulta)) return BadRequest();
        return Ok(ApiResponse<IReadOnlyList<FacturaPagoResponse>>.Ok(await facturas.ObtenerPagosAsync(consulta, ct)));
    }

    private static bool ConsultaValida(ConsultaFacturaPos consulta) => consulta.IdFactura > 0 && IdsValidos(consulta.IdsRestaurante);
    private static bool IdsValidos(int[]? ids) => ids is not null && ids.All(id => id > 0);
}
