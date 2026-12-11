using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = FacturasSatLiquidacionesController.PermisoVer)]
[Route("api/finanzas/liquidaciones")]
public sealed class CentroLiquidacionesController(ICentroLiquidaciones centro) : ControllerBase
{
    [HttpGet("centro-liquidaciones")]
    public async Task<ActionResult<ApiResponse<LiquidacionBootstrapResponse>>> Contexto(CancellationToken ct) =>
        Ok(ApiResponse<LiquidacionBootstrapResponse>.Ok(await centro.ObtenerContextoAsync(ct)));

    [HttpGet]
    public async Task<ActionResult<ApiResponse<CatalogoPagina<LiquidacionResumenResponse>>>> Listar(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] int? idTipoLiquidacion = null,
        [FromQuery] int? idUbicacion = null, [FromQuery] string? estadoActual = null, [FromQuery] DateTime? fechaInicio = null,
        [FromQuery] DateTime? fechaFin = null, [FromQuery] string? searchTerm = null, CancellationToken ct = default)
    {
        if (fechaInicio?.Date > fechaFin?.Date)
            return BadRequest(ApiResponse<CatalogoPagina<LiquidacionResumenResponse>>.Fail("La fecha inicial no puede ser posterior a la fecha final."));

        var consulta = new ConsultaLiquidaciones(page, pageSize, idTipoLiquidacion, idUbicacion, estadoActual, fechaInicio, fechaFin, searchTerm);
        return Ok(ApiResponse<CatalogoPagina<LiquidacionResumenResponse>>.Ok(await centro.ListarAsync(consulta, ct)));
    }

    [HttpGet("{idLiquidacion:int}")]
    public async Task<ActionResult<ApiResponse<LiquidacionExpedienteResponse>>> Expediente(int idLiquidacion, CancellationToken ct)
    {
        var resultado = await centro.ObtenerAsync(idLiquidacion, ct);
        return resultado is null
            ? NotFound(ApiResponse<LiquidacionExpedienteResponse>.Fail("La liquidación no existe."))
            : Ok(ApiResponse<LiquidacionExpedienteResponse>.Ok(resultado));
    }
}
