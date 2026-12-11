using System.Security.Claims;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/reportes/libros-ventas")]
public sealed class LibrosVentasController(ILibrosFiscales libros, ErpRestaurantesAutorizados alcance) : ControllerBase
{
    internal const string PermisoVer = "finanzas.reportes-ventas.libros-ventas.ver";
    internal const string PermisoLibroCompras = "finanzas.reportes-ventas.libro-compras.ver";

    [HttpGet]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<ReporteLibroVentasLoteResponse>>> Generar(
        [FromQuery] int? mes, [FromQuery] int? anio, [FromQuery] int? folioInicial,
        [FromQuery] int? idPais, [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante, CancellationToken ct)
    {
        if (mes is not (>= 1 and <= 12) || anio is not (>= 2000 and <= 2100))
            return BadRequest(ApiResponse<ReporteLibroVentasLoteResponse>.Fail("Selecciona un mes y año válidos para generar el Libro de Ventas."));

        var tiendas = await ObtenerTiendasAsync(idPais, idsRestaurante, ct);
        if (tiendas.Length == 0)
            return BadRequest(ApiResponse<ReporteLibroVentasLoteResponse>.Fail("Selecciona uno o varios restaurantes autorizados."));

        var resultado = await libros.GenerarVentasAsync(mes.Value, anio.Value, folioInicial, tiendas, ObtenerSolicitud(), ct);
        return Ok(ApiResponse<ReporteLibroVentasLoteResponse>.Ok(resultado));
    }

    [HttpPost("/api/finanzas/reportes/libros-compras/registrar-generacion")]
    [Authorize(Policy = PermisoLibroCompras)]
    public async Task<ActionResult<ApiResponse<object?>>> RegistrarLibroCompras(LibroComprasGenerado solicitud, CancellationToken ct)
    {
        if (solicitud.Mes is < 1 or > 12 || solicitud.Anio is < 2000 or > 2100 || solicitud.FolioInicial < 1)
            return BadRequest(ApiResponse<object?>.Fail("Selecciona un mes, año y folio inicial válidos para el Libro de Compras."));

        await libros.RegistrarComprasAsync(solicitud, ObtenerSolicitud(), ct);
        return Ok(ApiResponse<object?>.Ok(null, "Generación registrada correctamente."));
    }

    [HttpGet("resumen")]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<ResumenLibroVentasResponse>>> Resumen(
        [FromQuery] int mes, [FromQuery] int anio, [FromQuery] int idPais,
        [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante, CancellationToken ct)
    {
        if (mes is < 1 or > 12 || anio is < 2000 or > 2100 || idPais <= 0)
            return BadRequest(ApiResponse<ResumenLibroVentasResponse>.Fail("Selecciona un mes, año y país válidos."));

        var tiendas = await ObtenerTiendasAsync(idPais, idsRestaurante, ct);
        return Ok(ApiResponse<ResumenLibroVentasResponse>.Ok(await libros.ObtenerResumenAsync(mes, anio, tiendas, ct)));
    }

    [HttpGet("historial")]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<ReporteLibroVentasHistorialResponse>>> Historial(
        [FromQuery] int? mes, [FromQuery] int? anio, [FromQuery] int? idPais,
        [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante, CancellationToken ct)
    {
        if (mes.HasValue != anio.HasValue || mes is < 1 or > 12 || anio is < 2000 or > 2100)
            return BadRequest(ApiResponse<ReporteLibroVentasHistorialResponse>.Fail("Selecciona un mes y año válidos para consultar el historial."));

        var tiendas = await ObtenerTiendasAsync(idPais, idsRestaurante, ct);
        var resultado = await libros.ObtenerHistorialAsync(mes, anio, tiendas, ct);
        return Ok(ApiResponse<ReporteLibroVentasHistorialResponse>.Ok(resultado));
    }

    private async Task<int[]> ObtenerTiendasAsync(int? idPais, int[]? solicitadas, CancellationToken ct)
    {
        var permitidas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);
        return ReportesVentasController.FiltrarTiendas(permitidas, solicitadas);
    }

    private ContextoOperacion ObtenerSolicitud()
    {
        var sujeto = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return new(int.TryParse(sujeto, out var usuario) ? usuario : null,
            HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier);
    }
}
