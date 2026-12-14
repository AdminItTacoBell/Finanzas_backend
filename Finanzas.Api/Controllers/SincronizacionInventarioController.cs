using System.Security.Claims;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = PermisoVer)]
[Route("api/finanzas/reportes/sincronizacion-inventario")]
public sealed class SincronizacionInventarioController(ISincronizacionInventario reporte) : ControllerBase
{
    internal const string PermisoVer = "inventario.reportes.sincronizacion-inventario.ver";

    [HttpGet]
    public async Task<ActionResult<ApiResponse<SincronizacionInventarioResponse>>> Obtener(
        [FromQuery] DateTime? fechaInicio = null,
        [FromQuery] DateTime? fechaFin = null,
        [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante = null,
        CancellationToken ct = default)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!int.TryParse(usuario, out _))
            return Unauthorized(ApiResponse<SincronizacionInventarioResponse>.Fail("Sesion no valida."));

        if (fechaInicio?.Date is not { } inicio || fechaFin?.Date is not { } fin ||
            inicio > fin || fin == DateTime.MaxValue.Date || idsRestaurante?.Any(id => id <= 0) == true)
            return BadRequest(ApiResponse<SincronizacionInventarioResponse>.Fail(
                "Indica un rango de fechas valido y restaurantes con identificadores positivos."));

        var filas = await reporte.ConsultarSincronizacionAsync(DateOnly.FromDateTime(inicio), DateOnly.FromDateTime(fin),
            idsRestaurante is { Length: > 0 } ? idsRestaurante : null, ct);
        var resultado = new SincronizacionInventarioResponse(inicio, fin, SincronizacionInventarioConteos.Totalizar(filas), filas);
        return Ok(ApiResponse<SincronizacionInventarioResponse>.Ok(resultado, "Solicitud completada correctamente."));
    }
}
