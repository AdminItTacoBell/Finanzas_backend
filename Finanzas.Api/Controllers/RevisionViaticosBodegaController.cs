using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/viaticos-bodega")]
public sealed class RevisionViaticosBodegaController(IRevisionViaticosBodega revision, IListadosLiquidaciones expedientes,
    ContextoOperacion contexto, ErpInternalApiClient erp, ILogger<RevisionViaticosBodegaController> logger) : ControllerBase
{
    [HttpPut("{id:int}/detalles/{idDetalle:int}/estado-revision")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaExpediente)]
    public async Task<IActionResult> RevisarDetalle(int id, int idDetalle, RevisionDetalleBodega solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var resultado = await revision.RevisarDetalleBodegaAsync(id, idDetalle, solicitud, contexto, ct);
            if (resultado is null)
                return NotFound();
            await NotificarAsync(id, resultado.Saldo, ct);
            var expediente = (await expedientes.ExpedientesBodegaAsync([id], ct)).SingleOrDefault();
            var detalle = expediente?.Detalles.SingleOrDefault(x => x.IdLiquidacionDetalle == idDetalle);
            return detalle is null ? NotFound() : Ok(ApiResponse<DetalleExpedienteLiquidacion>.Ok(detalle, "Estado actualizado correctamente."));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    [HttpPost("{id:int}/finalizar-revision-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaGerencia)]
    public Task<IActionResult> FinalizarGerente(int id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] string? comentario, CancellationToken ct) =>
        DecidirAsync(id, AccionBodega.FinalizarGerente, comentario, "Revisión finalizada correctamente.", ct);

    [HttpPost("{id:int}/revertir-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaGerencia)]
    public Task<IActionResult> RevertirGerente(int id, CancellationToken ct) =>
        DecidirAsync(id, AccionBodega.RevertirGerente, null, "Rechazo revertido correctamente.", ct);

    [HttpPost("{id:int}/aprobar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaFinanzas)]
    public Task<IActionResult> AprobarFinanzas(int id, DecisionViaticoBodega solicitud, CancellationToken ct) =>
        DecidirAsync(id, AccionBodega.AprobarFinanzas, solicitud.Comentario, "Liquidación aprobada correctamente.", ct);

    [HttpPost("{id:int}/rechazar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaFinanzas)]
    public Task<IActionResult> RechazarFinanzas(int id, DecisionViaticoBodega solicitud, CancellationToken ct) =>
        DecidirAsync(id, AccionBodega.RechazarFinanzas, solicitud.Comentario, "Liquidación rechazada correctamente.", ct);

    [HttpPost("{id:int}/revertir-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.BodegaFinanzas)]
    public Task<IActionResult> RevertirFinanzas(int id, CancellationToken ct) =>
        DecidirAsync(id, AccionBodega.RevertirFinanzas, null, "Rechazo revertido correctamente.", ct);

    private async Task<IActionResult> DecidirAsync(int id, AccionBodega accion, string? comentario, string mensaje, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            if (!await revision.DecidirBodegaAsync(id, accion, comentario, contexto, ct))
                return NotFound();
            await NotificarAsync(id, null, ct);
            var expediente = (await expedientes.ExpedientesBodegaAsync([id], ct)).SingleOrDefault();
            return expediente is null ? NotFound() : Ok(ApiResponse<ViaticoBodegaExpediente>.Ok(expediente, mensaje));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task NotificarAsync(int id, SaldoChequeActualizado? saldo, CancellationToken ct)
    {
        try
        {
            var publicado = await erp.NotificarAsync<object>("api/internal/finanzas/alertas/revision-viaticos-bodega",
                new { Saldo = saldo }, ct);
            if (publicado is null)
                logger.LogWarning("El ERP no confirmó el aviso de revisión de Bodega {IdLiquidacion}.", id);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("La revisión de Bodega {IdLiquidacion} se registró y el ERP no pudo recibir el aviso.", id);
        }
    }
}
