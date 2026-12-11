using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = PermisoSobres)]
[Route("api/finanzas/reportes")]
public sealed class ReportesSobresController(IReportesSobres reportes, ErpRestaurantesAutorizados alcance) : ControllerBase
{
    internal const string PermisoSobres = "finanzas.reporte-sobres.ver";

    [HttpGet("sobres")]
    public async Task<ActionResult<ApiResponse<ReporteSobreCatalogoResponse>>> Catalogo(
        [FromQuery] DateTime? fechaInicio, [FromQuery] DateTime? fechaFin,
        [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante, [FromQuery(Name = "tipoAlerta")] string[]? tiposAlerta,
        [FromQuery] int? idPais, CancellationToken ct, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 11, [FromQuery] bool cargarTodos = false)
    {
        if (fechaInicio?.Date is not { } desde || fechaFin?.Date is not { } hasta ||
            !ReportesVentasController.FechaValida(desde) || !ReportesVentasController.FechaValida(hasta) || desde > hasta)
            return BadRequest(ApiResponse<ReporteSobreCatalogoResponse>.Fail("Selecciona un rango de fechas válido para consultar los sobres."));

        var permitidas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);
        var tiendas = ReportesVentasController.FiltrarTiendas(permitidas, idsRestaurante);
        var resultado = await reportes.GetSobresCatalogoAsync(desde, hasta, page, pageSize, tiendas, tiposAlerta, ct, cargarTodos);
        return Ok(ApiResponse<ReporteSobreCatalogoResponse>.Ok(resultado));
    }

    [HttpGet("sobre")]
    public Task<ActionResult<ApiResponse<ReporteSobreResponse>>> Detalle(
        [FromQuery] int idCierreRestaurante, [FromQuery] int? codigoCajero, [FromQuery] int? idPais, CancellationToken ct) =>
        ConsultarCierreAsync(idCierreRestaurante, idPais,
            tiendas => reportes.GetSobreAsync(idCierreRestaurante, codigoCajero, tiendas, ct), ct);

    [HttpGet("sobre/descuadre")]
    public Task<ActionResult<ApiResponse<ReporteSobreDescuadreResponse>>> Descuadre(
        [FromQuery] int idCierreRestaurante, [FromQuery] int? idPais, CancellationToken ct) =>
        ConsultarCierreAsync(idCierreRestaurante, idPais,
            tiendas => reportes.GetSobreDescuadreAsync(idCierreRestaurante, tiendas, ct), ct);

    [HttpGet("sobre/puntos-venta-filtro")]
    public Task<ActionResult<ApiResponse<IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse>>>> PuntosVenta(
        [FromQuery] int idCierreRestaurante, [FromQuery] int? idPais, CancellationToken ct) =>
        ConsultarCierreAsync(idCierreRestaurante, idPais,
            tiendas => reportes.GetSobrePuntosVentaFiltroAsync(idCierreRestaurante, tiendas, ct), ct);

    private async Task<ActionResult<ApiResponse<T>>> ConsultarCierreAsync<T>(
        int idCierreRestaurante, int? idPais, Func<int[], Task<T>> consultar, CancellationToken ct)
    {
        if (idCierreRestaurante <= 0)
            return BadRequest(ApiResponse<T>.Fail("Selecciona un cierre de restaurante."));

        var tiendas = await alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);
        try
        {
            return Ok(ApiResponse<T>.Ok(await consultar(tiendas)));
        }
        catch (SobreNoDisponibleException error)
        {
            return BadRequest(ApiResponse<T>.Fail(error.Message));
        }
    }
}
