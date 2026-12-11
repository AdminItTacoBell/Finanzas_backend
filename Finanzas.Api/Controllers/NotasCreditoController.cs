using System.Security.Claims;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/notas-credito")]
public sealed class NotasCreditoController(INotasCredito notas) : ControllerBase
{
    internal const string Ver = "finanzas.notas-credito.ver";
    internal const string Crear = "finanzas.notas-credito.crear";
    internal const string Editar = "finanzas.notas-credito.editar";
    internal const string Estado = "finanzas.notas-credito.estado";

    [HttpGet]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Listar([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery(Name = "idRestaurante")] int[]? idsRestaurante = null, [FromQuery] DateTime? fechaInicio = null,
        [FromQuery] DateTime? fechaFin = null, [FromQuery] string? searchTerm = null, [FromQuery] int? idPais = null,
        CancellationToken ct = default)
    {
        if (fechaInicio?.Date > fechaFin?.Date)
            return BadRequest(ApiResponse<CatalogoPagina<NotaCredito>>.Fail("La fecha inicial no puede ser mayor que la fecha final."));
        var consulta = new NotaCreditoConsulta(Math.Max(1, page), pageSize < 1 ? 10 : Math.Min(100, pageSize),
            idsRestaurante?.Where(id => id > 0).Distinct().ToArray() ?? [], fechaInicio, fechaFin,
            string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim(), idPais is > 0 ? idPais : null);
        return Ok(ApiResponse<CatalogoPagina<NotaCredito>>.Ok(await notas.ListarAsync(consulta, ct)));
    }

    [HttpGet("{id:long}")]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Detalle(long id, CancellationToken ct) =>
        Responder(await notas.ObtenerAsync(id, ct));

    [HttpPost]
    [Authorize(Policy = Crear)]
    public Task<ActionResult> Registrar(NotaCreditoCambio entrada, CancellationToken ct) =>
        EjecutarCambioAsync(actor => notas.GuardarAsync(null, entrada, actor, ct));

    [HttpPut("{id:long}")]
    [Authorize(Policy = Editar)]
    public Task<ActionResult> Actualizar(long id, NotaCreditoCambio entrada, CancellationToken ct) =>
        EjecutarCambioAsync(actor => notas.GuardarAsync(id, entrada, actor, ct));

    [HttpPatch("{id:long}/estado")]
    [Authorize(Policy = Estado)]
    public Task<ActionResult> CambiarEstado(long id, EstadoNotaCredito entrada, CancellationToken ct) =>
        EjecutarCambioAsync(actor => notas.CambiarEstadoAsync(id, entrada.Estado, actor, ct));

    private async Task<ActionResult> EjecutarCambioAsync(Func<ContextoOperacion, Task<NotaCredito?>> accion)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario))
            return Unauthorized();
        try
        {
            var actor = new ContextoOperacion(usuario, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier);
            return Responder(await accion(actor));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<NotaCredito>.Fail(ex.Message));
        }
    }

    private ActionResult Responder(NotaCredito? nota) => nota is null
        ? NotFound(ApiResponse<NotaCredito>.Fail("La nota de crédito no existe."))
        : Ok(ApiResponse<NotaCredito>.Ok(nota));

    public sealed record EstadoNotaCredito(int Estado);
}
