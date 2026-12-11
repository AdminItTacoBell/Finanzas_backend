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
public sealed class DashboardVentasController(IDashboardVentas dashboard, ErpRestaurantesAutorizados alcance) : ControllerBase
{
    internal const string PermisoDashboard = "finanzas.dashboard.ver";
    internal const string PermisoUltimaFecha = "finanzas.reportes-ventas.ultima-fecha";

    [HttpGet("dashboard")]
    [Authorize(Policy = PermisoDashboard)]
    public async Task<ActionResult<ApiResponse<DashboardFinanzasResponse>>> Resumen(
        [FromQuery] ReportesVentasController.ConsultaRango consulta, CancellationToken ct, [FromQuery] bool incluirProductos = true)
    {
        if (!RangoValido(consulta))
            return BadRequest(ApiResponse<DashboardFinanzasResponse>.Fail("Selecciona un rango de fechas válido para el dashboard."));

        var tiendas = await ObtenerTiendasAsync(consulta.IdPais, consulta.IdRestaurante, ct, permitirSinPais: true);
        var resultado = await dashboard.GetDashboardAsync(consulta.FechaInicio!.Value.Date,
            consulta.FechaFin!.Value.Date, tiendas, ct, incluirProductos);
        return Ok(ApiResponse<DashboardFinanzasResponse>.Ok(resultado));
    }

    [HttpGet("dashboard/productos")]
    [Authorize(Policy = PermisoDashboard)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DashboardTopProductoResponse>>>> Productos(
        [FromQuery] ReportesVentasController.ConsultaRango consulta, CancellationToken ct)
    {
        if (consulta.IdPais is null or <= 0 || !RangoValido(consulta))
            return BadRequest(ApiResponse<IReadOnlyList<DashboardTopProductoResponse>>.Fail("Selecciona un país y un rango de fechas válido."));

        var tiendas = await ObtenerTiendasAsync(consulta.IdPais, consulta.IdRestaurante, ct);
        var productos = await dashboard.GetDashboardProductosAsync(consulta.FechaInicio!.Value.Date,
            consulta.FechaFin!.Value.Date, tiendas, ct);
        return Ok(ApiResponse<IReadOnlyList<DashboardTopProductoResponse>>.Ok(productos));
    }

    [HttpGet("dashboard-tiempo-real")]
    [Authorize(Policy = PermisoDashboard)]
    public async Task<ActionResult<ApiResponse<DashboardTiempoRealResponse>>> TiempoReal(
        [FromQuery] int? idPais, [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante, CancellationToken ct)
    {
        var tiendas = await ObtenerTiendasAsync(idPais, idsRestaurante, ct, permitirSinPais: true);
        var resultado = await dashboard.GetDashboardTiempoRealAsync(DateTime.Today, tiendas, ct);
        return Ok(ApiResponse<DashboardTiempoRealResponse>.Ok(resultado));
    }

    [HttpGet("ultima-fecha-ventas")]
    [Authorize(Policy = PermisoUltimaFecha)]
    public async Task<ActionResult<ApiResponse<ReporteVentasUltimaFechaResponse>>> UltimaFecha(
        [FromQuery] int? idPais, CancellationToken ct)
    {
        var tiendas = await ObtenerTiendasAsync(idPais, null, ct);
        var resultado = await dashboard.GetUltimaFechaVentasAsync(tiendas, ct);
        return Ok(ApiResponse<ReporteVentasUltimaFechaResponse>.Ok(resultado));
    }

    private async Task<int[]> ObtenerTiendasAsync(int? idPais, int[]? solicitadas, CancellationToken ct, bool permitirSinPais = false)
    {
        var permitidas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct, permitirSinPais);
        return ReportesVentasController.FiltrarTiendas(permitidas, solicitadas);
    }

    private static bool RangoValido(ReportesVentasController.ConsultaRango consulta) =>
        consulta.FechaInicio?.Date is { } desde && consulta.FechaFin?.Date is { } hasta &&
        ReportesVentasController.FechaValida(desde) && ReportesVentasController.FechaValida(hasta) && desde <= hasta;
}
