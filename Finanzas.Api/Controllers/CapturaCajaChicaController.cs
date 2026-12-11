using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/caja-chica-restaurante")]
public sealed class CapturaCajaChicaController(ICapturaCajaChica captura, ContextoOperacion contexto, IAuthorizationService autorizacion,
    ErpInternalApiClient erp, ILogger<CapturaCajaChicaController> logger) : ControllerBase
{
    internal const string RegistrarRecibo = "finanzas.liquidaciones.caja-chica-restaurante.documento-no-fiscal";
    internal const string VerContexto = "ContextoCapturaCajaChica";

    [HttpGet("contexto-creacion")]
    [HttpGet("bootstrap")]
    [Authorize(Policy = VerContexto)]
    public async Task<IActionResult> Contexto([FromQuery] int? idPais, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        var revisor = (await autorizacion.AuthorizeAsync(User, null, ListadosLiquidacionesController.CajaFinanzas)).Succeeded
            || (await autorizacion.AuthorizeAsync(User, null, ListadosLiquidacionesController.CajaGerencia)).Succeeded;
        try
        {
            return Ok(ApiResponse<ContextoCapturaCaja>.Ok(await captura.ContextoCapturaCajaAsync(contexto.UsuarioId.Value, idPais, revisor, ct)));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    [HttpPost]
    [Authorize(Policy = FacturaSatBusquedaController.CrearCajaChica)]
    public Task<IActionResult> RegistrarFactura(CapturaFacturasCaja solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarFacturaCajaAsync(solicitud, contexto, ct), "Liquidación registrada correctamente.", ct);

    [HttpPost("documento-no-fiscal")]
    [Authorize(Policy = RegistrarRecibo)]
    public Task<IActionResult> RegistrarDocumento(CapturaRecibosCaja solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarReciboCajaAsync(solicitud, contexto, ct), "Documento no fiscal registrado correctamente.", ct);

    private async Task<IActionResult> RegistrarAsync(Func<Task<CajaChicaRegistrada>> registrar, string mensaje, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        CajaChicaRegistrada caja;
        try
        {
            caja = await registrar();
        }
        catch (Exception ex) when (ex is EscrituraChequeInvalidaException or FacturaSatNoDisponibleException)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }

        try
        {
            var publicado = await erp.NotificarAsync<object>("api/internal/finanzas/cheques/captura-liquidacion",
                new { caja.IdCheque, SaldoActual = caja.SaldoChequeActual, caja.IdLiquidacion, Tipo = "CAJA_CHICA_RESTAURANTE" }, ct);
            if (publicado is null)
                logger.LogWarning("El ERP no confirmó el aviso de Caja Chica {IdLiquidacion}.", caja.IdLiquidacion);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("Caja Chica {IdLiquidacion} se registró y el ERP no pudo recibir el aviso.", caja.IdLiquidacion);
        }

        return Ok(ApiResponse<CajaChicaRegistrada>.Ok(caja, mensaje));
    }
}
