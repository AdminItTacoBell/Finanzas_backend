using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = PermisoVer)]
[Route("api/finanzas/liquidaciones/facturas-sat")]
public sealed class FacturasSatLiquidacionesController(IFacturaSatDetalle facturas) : ControllerBase
{
    internal const string PermisoVer = "finanzas.liquidaciones.ver";

    [HttpGet("{idFacturaSat:int}/detalle")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaSatDetalleItem>>>> Detalle(
        int idFacturaSat, CancellationToken ct)
    {
        var detalle = await facturas.ObtenerAsync(idFacturaSat, ct);
        return Ok(ApiResponse<IReadOnlyList<FacturaSatDetalleItem>>.Ok(detalle));
    }
}
