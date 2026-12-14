using System.Security.Claims;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = PermisoVer)]
[Route("api/finanzas/reportes/sincronizacion-inventario")]
public sealed class SincronizacionInventarioController(ISincronizacionInventario reporte) : ControllerBase
{
    internal const string PermisoVer = "inventario.reportes.sincronizacion-inventario.ver";

    [HttpPost("detalle")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>>> Detalle(
        ConsultaConciliacionInventario consulta,
        [FromServices] IConciliacionInventarioDetalle detalle,
        [FromServices] ErpRestaurantesAutorizados alcance,
        CancellationToken ct)
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!int.TryParse(usuario, out var idUsuario) || idUsuario <= 0)
            return Unauthorized(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail("Sesión no válida."));

        if (consulta.IdRestaurante <= 0 || consulta.Fecha == default ||
            consulta.Fecha.Date == DateTime.MaxValue.Date || consulta.Referencias?.Count > 10000)
            return BadRequest(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail(
                "Indica un restaurante y una fecha válidos."));

        var idsPermitidos = await alcance.ObtenerAsync(null, Request.Headers.Authorization.ToString(), ct,
            permitirSinPais: true, modulo: "INVENTARIO");
        if (!idsPermitidos.Contains(consulta.IdRestaurante))
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail("El restaurante no está asignado a tu usuario."));

        try
        {
            var datos = await detalle.ConsultarDetalleAsync(consulta, ct);
            return Ok(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Ok(datos, "Detalle consultado."));
        }
        catch (SqlException ex) when (ex.Number == 52101)
        {
            return BadRequest(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail(
                "La consulta supera las 10,000 facturas. Reduce las referencias e intenta de nuevo."));
        }
    }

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
