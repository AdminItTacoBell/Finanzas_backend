using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/viaticos-oficina")]
public sealed class RevisionViaticosOficinaController(IRevisionViaticosOficina revision, IListadosLiquidaciones consultas,
    ContextoOperacion contexto, ErpInternalApiClient erp, ILogger<RevisionViaticosOficinaController> logger) : ControllerBase
{
    internal const string RevisarDetalle = "RevisarDetalleViaticoOficina";

    [HttpPost("{id:int}/enviar")]
    [Authorize(Policy = FacturaSatBusquedaController.CrearOficina)]
    public Task<IActionResult> Enviar(int id, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.Enviar, null, "Liquidación enviada al gerente correctamente.", ct);

    [HttpPost("{id:int}/finalizar-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.OficinaGerencia)]
    public Task<IActionResult> FinalizarGerente(int id, DecisionViaticoOficina solicitud, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.FinalizarGerente, solicitud, "Revisión del gerente finalizada.", ct);

    [HttpPost("{id:int}/revertir-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.OficinaGerencia)]
    public Task<IActionResult> RevertirGerente(int id, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.RevertirGerente, null, "Rechazo revertido correctamente.", ct);

    [HttpPost("{id:int}/aprobar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.OficinaFinanzas)]
    public Task<IActionResult> AprobarFinanzas(int id, DecisionViaticoOficina solicitud, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.AprobarFinanzas, solicitud, "Liquidación aprobada por finanzas.", ct);

    [HttpPost("{id:int}/rechazar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.OficinaFinanzas)]
    public Task<IActionResult> RechazarFinanzas(int id, DecisionViaticoOficina solicitud, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.RechazarFinanzas, solicitud, "Liquidación rechazada.", ct);

    [HttpPost("{id:int}/revertir-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.OficinaFinanzas)]
    public Task<IActionResult> RevertirFinanzas(int id, CancellationToken ct) =>
        DecidirAsync(id, AccionOficina.RevertirFinanzas, null, "Rechazo de finanzas revertido.", ct);

    [HttpPatch("{id:int}/detalles/{idDetalle:int}/estado")]
    [Authorize(Policy = RevisarDetalle)]
    public async Task<IActionResult> Revisar(int id, int idDetalle, RevisionDetalleOficina solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var cambio = await revision.RevisarDetalleAsync(id, idDetalle, solicitud, contexto, ct);
            if (cambio is null)
                return NotFound(ApiResponse<object>.Fail("Detalle no encontrado."));

            if (cambio.Aviso is not null)
                await NotificarAsync(id, cambio.Aviso, false, ct);
            var expediente = await consultas.ExpedienteOficinaAsync(id, ct);
            var detalle = expediente?.Detalles.SingleOrDefault(x => x.IdLiquidacionDetalle == idDetalle);
            return detalle is null ? NotFound(ApiResponse<object>.Fail("Detalle no encontrado."))
                : Ok(ApiResponse<ViaticoOficinaDetalle>.Ok(detalle, "Estado del detalle actualizado."));
        }
        catch (CapturaOficinaInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task<IActionResult> DecidirAsync(int id, AccionOficina accion, DecisionViaticoOficina? solicitud, string mensaje, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var cambio = await revision.DecidirAsync(id, accion, solicitud, contexto, ct);
            if (cambio is null)
                return NotFound(ApiResponse<object>.Fail("Liquidación no encontrada."));
            await NotificarAsync(id, cambio.Aviso, true, ct);
            var expediente = await consultas.ExpedienteOficinaAsync(id, ct);
            return expediente is null ? NotFound(ApiResponse<object>.Fail("Liquidación no encontrada."))
                : Ok(ApiResponse<ViaticoOficinaExpediente>.Ok(expediente, mensaje));
        }
        catch (CapturaOficinaInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task NotificarAsync(int id, AvisoRevisionOficina? aviso, bool invalidarIndicadores, CancellationToken ct)
    {
        try
        {
            var publicado = await erp.NotificarAsync<object>("api/internal/finanzas/alertas/revision-viaticos-oficina",
                new { Aviso = aviso, InvalidarIndicadores = invalidarIndicadores }, ct);
            if (publicado is null)
                logger.LogWarning("El ERP no confirmó el aviso de la liquidación {IdLiquidacion}.", id);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("La liquidación {IdLiquidacion} se actualizó y el ERP no pudo recibir el aviso.", id);
        }
    }
}
