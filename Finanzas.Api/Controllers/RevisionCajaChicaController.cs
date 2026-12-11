using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/caja-chica-restaurante")]
public sealed class RevisionCajaChicaController(IRevisionCajaChica revision, IMisLiquidaciones expedientes, IAuthorizationService autorizacion,
    ContextoOperacion contexto, ErpInternalApiClient erp, ILogger<RevisionCajaChicaController> logger) : ControllerBase
{
    internal const string RevisarDetalle = "RevisarDetalleCajaChica";

    [HttpPost("{id:int}/enviar")]
    [Authorize(Policy = FacturaSatBusquedaController.CrearCajaChica)]
    public Task<IActionResult> Enviar(int id, CancellationToken ct) => CambiarAsync(id, AccionCaja.Enviar, null, ct);

    [HttpPost("{id:int}/finalizar-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.CajaGerencia)]
    public Task<IActionResult> FinalizarGerente(int id, DecisionCajaChica solicitud, CancellationToken ct) =>
        CambiarAsync(id, AccionCaja.FinalizarGerente, solicitud.Comentario, ct);

    [HttpPost("{id:int}/revertir-gerente")]
    [Authorize(Policy = ListadosLiquidacionesController.CajaGerencia)]
    public Task<IActionResult> RevertirGerente(int id, CancellationToken ct) => CambiarAsync(id, AccionCaja.RevertirGerente, null, ct);

    [HttpPost("{id:int}/reenviar-rechazada")]
    [Authorize(Policy = FacturaSatBusquedaController.CrearCajaChica)]
    public Task<IActionResult> Reenviar(int id, CancellationToken ct) => CambiarAsync(id, AccionCaja.Reenviar, null, ct);

    [HttpPost("{id:int}/aprobar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.CajaFinanzas)]
    public Task<IActionResult> AprobarFinanzas(int id, DecisionCajaChica solicitud, CancellationToken ct) =>
        CambiarAsync(id, AccionCaja.AprobarFinanzas, solicitud.Comentario, ct);

    [HttpPost("{id:int}/rechazar-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.CajaFinanzas)]
    public Task<IActionResult> RechazarFinanzas(int id, DecisionCajaChica solicitud, CancellationToken ct) =>
        CambiarAsync(id, AccionCaja.RechazarFinanzas, solicitud.Comentario, ct);

    [HttpPost("{id:int}/revertir-finanzas")]
    [Authorize(Policy = ListadosLiquidacionesController.CajaFinanzas)]
    public Task<IActionResult> RevertirFinanzas(int id, CancellationToken ct) => CambiarAsync(id, AccionCaja.RevertirFinanzas, null, ct);

    [HttpPut("{id:int}/corregir-rechazada")]
    [Authorize(Policy = FacturaSatBusquedaController.CrearCajaChica)]
    public async Task<IActionResult> Corregir(int id, CorreccionCajaChica solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var cambio = await revision.CorregirCajaAsync(id, solicitud, contexto, ct);
            return cambio is null ? NotFound() : await ResponderExpedienteAsync(id, cambio.Saldo, ct);
        }
        catch (Exception ex) when (ex is EscrituraChequeInvalidaException or FacturaSatNoDisponibleException)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }

    [HttpPatch("{id:int}/detalles/{idDetalle:int}/estado")]
    [Authorize(Policy = RevisarDetalle)]
    public async Task<IActionResult> Revisar(int id, int idDetalle, RevisionDetalleCaja solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        var gerencia = (await autorizacion.AuthorizeAsync(User, null, ListadosLiquidacionesController.CajaGerencia)).Succeeded;
        var finanzas = (await autorizacion.AuthorizeAsync(User, null, ListadosLiquidacionesController.CajaFinanzas)).Succeeded;
        try
        {
            var cambio = await revision.RevisarDetalleCajaAsync(id, idDetalle, solicitud, gerencia, finanzas, contexto, ct);
            if (cambio is null)
                return NotFound();
            if (cambio.Saldo is not null)
                await NotificarAsync(id, cambio.Saldo, false, ct);
            var expediente = await expedientes.ExpedienteAsync(id, null, ct);
            var detalle = expediente?.Detalles.SingleOrDefault(x => x.IdLiquidacionDetalle == idDetalle);
            return detalle is null ? NotFound() : Ok(ApiResponse<DetalleExpedienteLiquidacion>.Ok(detalle, "Estado del detalle actualizado."));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task<IActionResult> CambiarAsync(int id, AccionCaja accion, string? comentario, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            return !await revision.DecidirCajaAsync(id, accion, comentario, contexto, ct)
                ? NotFound() : await ResponderExpedienteAsync(id, null, ct);
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task<IActionResult> ResponderExpedienteAsync(int id, SaldoChequeActualizado? saldo, CancellationToken ct)
    {
        await NotificarAsync(id, saldo, true, ct);
        var expediente = await expedientes.ExpedienteAsync(id, null, ct);
        return expediente is null ? NotFound() : Ok(ApiResponse<CajaChicaExpediente>.Ok(expediente));
    }

    private async Task NotificarAsync(int id, SaldoChequeActualizado? saldo, bool invalidarIndicadores, CancellationToken ct)
    {
        try
        {
            var publicado = await erp.NotificarAsync<object>("api/internal/finanzas/alertas/revision-caja-chica",
                new { Saldo = saldo, InvalidarIndicadores = invalidarIndicadores }, ct);
            if (publicado is null)
                logger.LogWarning("El ERP no confirmó el aviso de Caja Chica {IdLiquidacion}.", id);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("La revisión de Caja Chica {IdLiquidacion} se registró y el ERP no pudo recibir el aviso.", id);
        }
    }
}
