using System.Security.Claims;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/liquidaciones/caja-chica-restaurante")]
public sealed class MisLiquidacionesController(IMisLiquidaciones liquidaciones, IAuthorizationService autorizacion) : ControllerBase
{
    internal const string Permiso = "finanzas.liquidaciones.caja-chica-restaurante.mis-liquidaciones";
    internal const string VerExpediente = "VerExpedienteCajaChica";

    [HttpGet("{id:int}")]
    public async Task<ActionResult> Expediente(int id, [FromQuery] bool propio, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario))
            return Unauthorized();
        if (!(await autorizacion.AuthorizeAsync(User, propio ? Permiso : VerExpediente)).Succeeded)
            return Forbid();

        var expediente = await liquidaciones.ExpedienteAsync(id, propio ? usuario : null, ct);
        return expediente is null
            ? NotFound(ApiResponse<CajaChicaExpediente>.Fail("Liquidación no encontrada."))
            : Ok(ApiResponse<CajaChicaExpediente>.Ok(expediente));
    }

    [HttpPost("expedientes/lote")]
    [Authorize(Policy = VerExpediente)]
    public async Task<ActionResult> Expedientes([FromBody] SolicitudExpedientes solicitud, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out _))
            return Unauthorized();
        return Ok(ApiResponse<IReadOnlyList<CajaChicaExpediente>>.Ok(await liquidaciones.ExpedientesAsync(solicitud.Ids, ct)));
    }

    public sealed record SolicitudExpedientes(IReadOnlyList<int> Ids);

    [HttpGet("mis-liquidaciones")]
    [Authorize(Policy = Permiso)]
    public Task<ActionResult> Listado([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null,
        [FromQuery] DateTime? fechaInicio = null, [FromQuery] DateTime? fechaFin = null, [FromQuery] string? estadoActual = null,
        CancellationToken ct = default) =>
        ConsultarAsync(usuario => liquidaciones.ListarAsync(usuario, null, new(page, pageSize, searchTerm, fechaInicio, fechaFin, estadoActual), ct));

    [HttpGet("mis-liquidaciones/semanas")]
    [Authorize(Policy = Permiso)]
    public Task<ActionResult> Semanas([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null,
        [FromQuery] DateTime? fechaInicio = null, [FromQuery] DateTime? fechaFin = null, CancellationToken ct = default) =>
        ConsultarAsync(usuario => liquidaciones.SemanasAsync(usuario, new(page, pageSize, searchTerm, fechaInicio, fechaFin), ct));

    [HttpGet("mis-liquidaciones/semanas/{semana:int}")]
    [Authorize(Policy = Permiso)]
    public Task<ActionResult> Detalle(int semana, [FromQuery] int page = 1, [FromQuery] int pageSize = 100, [FromQuery] string? searchTerm = null,
        [FromQuery] DateTime? fechaInicio = null, [FromQuery] DateTime? fechaFin = null, CancellationToken ct = default) =>
        ConsultarAsync(usuario => liquidaciones.ListarAsync(usuario, semana, new(page, pageSize, searchTerm, fechaInicio, fechaFin), ct));

    private async Task<ActionResult> ConsultarAsync<T>(Func<int, Task<T>> consulta)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario))
            return Unauthorized();
        return Ok(ApiResponse<T>.Ok(await consulta(usuario)));
    }
}
