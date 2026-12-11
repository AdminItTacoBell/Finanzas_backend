using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(Policy = CuentasBancariasController.Reintegros)]
[Route("api/finanzas/liquidaciones/viaticos-oficina")]
public sealed class ReintegrosOficinaController(IReintegrosOficina reintegros, ContextoOperacion contexto,
    ErpInternalApiClient erp, ILogger<ReintegrosOficinaController> logger) : ControllerBase
{
    [HttpPost("{id:int}/reintegro")]
    public Task<IActionResult> Programar(int id, ProgramarReintegro datos, CancellationToken ct) =>
        CambiarAsync(() => reintegros.ProgramarAsync(id, datos, contexto, ct),
            "Reintegro guardado correctamente.", "Liquidación no encontrada.", ct);

    [HttpPost("reintegros/{id:int}/marcar-pagado")]
    public Task<IActionResult> Pagar(int id, PagarReintegro datos, CancellationToken ct) =>
        CambiarAsync(() => reintegros.PagarAsync(id, datos, contexto, ct),
            "Reintegro marcado como pagado.", "Reintegro no encontrado.", ct);

    private async Task<IActionResult> CambiarAsync(Func<Task<ViaticoOficinaReintegro?>> cambiar, string mensaje,
        string mensajeNoEncontrado, CancellationToken ct)
    {
        if (!contexto.UsuarioId.HasValue)
            return Unauthorized();
        ViaticoOficinaReintegro? resultado;
        try
        {
            resultado = await cambiar();
        }
        catch (ReintegroOficinaInvalidoException ex)
        {
            return BadRequest(ApiResponse<ViaticoOficinaReintegro>.Fail(ex.Message));
        }
        if (resultado is null)
            return NotFound(ApiResponse<ViaticoOficinaReintegro>.Fail(mensajeNoEncontrado));
        try
        {
            var aviso = await erp.PostAsync<object>("api/internal/finanzas/alertas/reintegros-oficina", new { }, ct);
            if (aviso is null)
                logger.LogWarning("Se guardó el reintegro {Id}, pero el ERP no confirmó la actualización del indicador.", resultado.IdLiquidacionReintegro);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("Se guardó el reintegro {Id}, pero el ERP no está disponible para actualizar el indicador.", resultado.IdLiquidacionReintegro);
        }
        return Ok(ApiResponse<ViaticoOficinaReintegro>.Ok(resultado, mensaje));
    }
}
