using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/dashboard-ventas")]
public sealed class DashboardVentasInternalController(IDashboardVentas dashboard) : ControllerBase
{
    [HttpPost("resumen")]
    public async Task<ActionResult<ApiResponse<DashboardFinanzasResponse>>> Resumen(ConsultaRango consulta, CancellationToken ct)
    {
        if (!RangoValido(consulta)) return BadRequest();
        var resumen = await dashboard.GetDashboardAsync(consulta.Desde.ToDateTime(TimeOnly.MinValue),
            consulta.Hasta.ToDateTime(TimeOnly.MinValue), consulta.IdsRestaurante, ct, consulta.IncluirProductos);
        return Ok(ApiResponse<DashboardFinanzasResponse>.Ok(resumen));
    }

    [HttpPost("productos")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DashboardTopProductoResponse>>>> Productos(ConsultaRango consulta, CancellationToken ct)
    {
        if (!RangoValido(consulta)) return BadRequest();
        var productos = await dashboard.GetDashboardProductosAsync(consulta.Desde.ToDateTime(TimeOnly.MinValue),
            consulta.Hasta.ToDateTime(TimeOnly.MinValue), consulta.IdsRestaurante, ct);
        return Ok(ApiResponse<IReadOnlyList<DashboardTopProductoResponse>>.Ok(productos));
    }

    [HttpPost("tiempo-real")]
    public async Task<ActionResult<ApiResponse<DashboardTiempoRealResponse>>> TiempoReal(ConsultaDia consulta, CancellationToken ct)
    {
        if (!IdsValidos(consulta.IdsRestaurante) || consulta.Fecha < new DateOnly(1753, 1, 1) || consulta.Fecha == DateOnly.MaxValue)
            return BadRequest();
        var resumen = await dashboard.GetDashboardTiempoRealAsync(consulta.Fecha.ToDateTime(TimeOnly.MinValue), consulta.IdsRestaurante, ct);
        return Ok(ApiResponse<DashboardTiempoRealResponse>.Ok(resumen));
    }

    [HttpPost("ultima-fecha")]
    public async Task<ActionResult<ApiResponse<ReporteVentasUltimaFechaResponse>>> UltimaFecha(ConsultaAlcance consulta, CancellationToken ct)
    {
        if (!IdsValidos(consulta.IdsRestaurante)) return BadRequest();
        var fecha = await dashboard.GetUltimaFechaVentasAsync(consulta.IdsRestaurante, ct);
        return Ok(ApiResponse<ReporteVentasUltimaFechaResponse>.Ok(fecha));
    }

    private static bool RangoValido(ConsultaRango consulta) => IdsValidos(consulta.IdsRestaurante) &&
        consulta.Desde >= new DateOnly(1753, 1, 1) && consulta.Desde <= consulta.Hasta && consulta.Hasta != DateOnly.MaxValue;

    private static bool IdsValidos(int[]? ids) => ids is not null && ids.All(id => id > 0);

    public sealed record ConsultaRango(DateOnly Desde, DateOnly Hasta, int[] IdsRestaurante, bool IncluirProductos);
    public sealed record ConsultaDia(DateOnly Fecha, int[] IdsRestaurante);
    public sealed record ConsultaAlcance(int[] IdsRestaurante);
}
