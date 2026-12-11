using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/dashboard-operativo")]
public sealed class DashboardOperativoController(IDashboardOperativo dashboard, ContextoOperacion contexto) : ControllerBase
{
    [HttpGet("filtros")]
    public Task<IActionResult> Filtros([FromQuery] int idPais, CancellationToken ct) =>
        ConsultarAsync(usuario => dashboard.FiltrosAsync(usuario, idPais, ct));

    [HttpGet]
    public Task<IActionResult> Consultar([FromQuery] DashboardOperativoConsulta consulta, CancellationToken ct) =>
        ConsultarAsync(usuario => dashboard.ConsultarAsync(usuario, consulta, ct));

    private async Task<IActionResult> ConsultarAsync<T>(Func<int, Task<T>> consultar)
    {
        if (contexto.UsuarioId is not > 0)
            return Unauthorized(ApiResponse<object>.Fail("Sesión no válida."));
        try
        {
            return Ok(ApiResponse<T>.Ok(await consultar(contexto.UsuarioId.Value), "Dashboard actualizado."));
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail(ex.Message)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }
}
