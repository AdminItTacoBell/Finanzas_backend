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
    internal const string PermisoReparar = "inventario.reportes.sincronizacion-inventario.reparar";

    [HttpPost("detalle")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>>> Detalle(
        ConsultaConciliacionInventario consulta,
        [FromServices] IConciliacionInventarioDetalle detalle,
        [FromServices] ErpRestaurantesAutorizados alcance,
        CancellationToken ct)
    {
        if (UsuarioActual() is null)
            return Unauthorized(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail("Sesión no válida."));

        if (consulta.IdRestaurante <= 0 || consulta.Fecha == default ||
            consulta.Fecha.Date == DateTime.MaxValue.Date || consulta.Referencias?.Count > 10000)
            return BadRequest(ApiResponse<IReadOnlyList<ConciliacionFacturaDetalle>>.Fail(
                "Indica un restaurante y una fecha válidos."));

        var idsPermitidos = await ObtenerAlcanceAsync(alcance, ct);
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

    [HttpPost("reparaciones")]
    [Authorize(Policy = PermisoReparar)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>>> Reparar(
        ConciliacionRepararRequest solicitud,
        [FromServices] IConciliacionInventarioDetalle conciliacion,
        [FromServices] ErpRestaurantesAutorizados alcance,
        CancellationToken ct)
    {
        if (UsuarioActual() is not { } idUsuario)
            return Unauthorized(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Fail("Sesión no válida."));

        if (solicitud.SolicitudId == Guid.Empty || solicitud.Motivo is not { Length: <= 500 }
            || solicitud.Motivo.Trim().Length < 5 || solicitud.Facturas is not { Count: > 0 and <= 100 }
            || solicitud.Facturas.Any(factura => factura is null || factura.IdFactura <= 0 || factura.VersionEsperada?.Length != 64)
            || solicitud.Facturas.Select(factura => factura.IdFactura).Distinct().Count() != solicitud.Facturas.Count)
            return BadRequest(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Fail(
                "Selecciona hasta 100 facturas válidas y escribe el motivo."));

        var idsPermitidos = await ObtenerAlcanceAsync(alcance, ct);
        if (idsPermitidos.Length == 0)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Fail(
                "Tu usuario no tiene restaurantes asignados para esta operación."));

        var resultados = await conciliacion.RepararAsync(solicitud, idUsuario, idsPermitidos, ct);
        return Ok(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Ok(resultados, "Solicitudes evaluadas."));
    }

    [HttpGet("reparaciones/{solicitudId:guid}")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>>> Seguimiento(
        Guid solicitudId,
        [FromServices] IConciliacionInventarioDetalle conciliacion,
        [FromServices] ErpRestaurantesAutorizados alcance,
        CancellationToken ct)
    {
        if (UsuarioActual() is null)
            return Unauthorized(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Fail("Sesión no válida."));

        if (solicitudId == Guid.Empty)
            return BadRequest(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Fail("Indica una solicitud válida."));

        var idsPermitidos = await ObtenerAlcanceAsync(alcance, ct);
        var resultados = idsPermitidos.Length == 0
            ? []
            : await conciliacion.ConsultarReparacionesAsync(solicitudId, idsPermitidos, ct);
        return Ok(ApiResponse<IReadOnlyList<ConciliacionReparacionResultado>>.Ok(resultados, "Seguimiento consultado."));
    }

    private int? UsuarioActual()
    {
        var usuario = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return int.TryParse(usuario, out var idUsuario) && idUsuario > 0 ? idUsuario : null;
    }

    private Task<int[]> ObtenerAlcanceAsync(ErpRestaurantesAutorizados alcance, CancellationToken ct) =>
        alcance.ObtenerAsync(null, Request.Headers.Authorization.ToString(), ct, permitirSinPais: true, modulo: "INVENTARIO");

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
