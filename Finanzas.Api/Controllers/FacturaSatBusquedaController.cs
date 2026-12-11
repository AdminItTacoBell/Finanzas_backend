using System.Security.Claims;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/liquidaciones")]
public sealed class FacturaSatBusquedaController(IFacturaSatBusqueda busqueda) : ControllerBase
{
    internal const string CrearCajaChica = "finanzas.liquidaciones.caja-chica-restaurante.crear";
    internal const string CrearOficina = "finanzas.liquidaciones.viaticos-oficina.crear";
    internal const string CrearBodega = "finanzas.liquidaciones.viaticos-bodega.crear";

    [HttpGet("caja-chica-restaurante/facturas-sat/search")]
    [Authorize(Policy = CrearCajaChica)]
    public async Task<ActionResult> CajaChica([FromQuery] string? term, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<FacturaSatEncontrada>>.Ok(await busqueda.BuscarCajaChicaAsync(term, ct)));

    [HttpGet("viaticos-oficina/facturas-sat/search")]
    [Authorize(Policy = CrearOficina)]
    public async Task<ActionResult> Oficina([FromQuery] string? term, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<FacturaSatEncontrada>>.Ok(await busqueda.BuscarOficinaAsync(term, ct)));

    [HttpGet("viaticos-bodega/facturas-sat/search")]
    [Authorize(Policy = CrearBodega)]
    public async Task<ActionResult> Bodega([FromQuery] string? term, [FromQuery] int? idCheque, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario))
            return Unauthorized();
        return Ok(ApiResponse<IReadOnlyList<FacturaSatEncontrada>>.Ok(await busqueda.BuscarBodegaAsync(usuario, idCheque, term, ct)));
    }
}
