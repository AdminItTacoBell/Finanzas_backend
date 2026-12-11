using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/viaticos-bodega")]
public sealed class CapturaViaticosBodegaController(ICapturaViaticosBodega captura, ContextoOperacion contexto,
    ErpInternalApiClient erp, ILogger<CapturaViaticosBodegaController> logger) : ControllerBase
{
    internal const string RegistrarRecibo = "finanzas.liquidaciones.viaticos-bodega.documento-no-fiscal";
    internal const string VerContexto = "ContextoCapturaViaticoBodega";
    internal const string VerCheques = "MisChequesViaticoBodega";

    [HttpGet("mis-cheques")]
    [Authorize(Policy = VerCheques)]
    public async Task<IActionResult> Cheques(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<ChequeListadoBodega>>.Ok(await captura.ChequesConViaticosAsync(ct)));

    [HttpGet("contexto-creacion")]
    [HttpGet("bootstrap")]
    [Authorize(Policy = VerContexto)]
    public async Task<IActionResult> Contexto([FromQuery] int? idPais, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            return Ok(ApiResponse<ContextoCapturaBodega>.Ok(await captura.ContextoCapturaBodegaAsync(contexto.UsuarioId.Value, idPais, ct)));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    [HttpPost]
    [Authorize(Policy = FacturaSatBusquedaController.CrearBodega)]
    public Task<IActionResult> RegistrarFactura(CapturaFacturaBodega solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarFacturaAsync(solicitud, contexto, ct), "Liquidación registrada correctamente.", ct);

    [HttpPost("documento-no-fiscal")]
    [Authorize(Policy = RegistrarRecibo)]
    public Task<IActionResult> RegistrarDocumento(CapturaReciboBodega solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarReciboAsync(solicitud, contexto, ct), "Documento no fiscal registrado correctamente.", ct);

    private async Task<IActionResult> RegistrarAsync(Func<Task<ViaticoBodegaRegistrado>> registrar, string mensaje, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        ViaticoBodegaRegistrado viatico;
        try
        {
            viatico = await registrar();
        }
        catch (Exception ex) when (ex is EscrituraChequeInvalidaException or FacturaSatNoDisponibleException)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }

        try
        {
            var publicado = await erp.NotificarAsync<object>("api/internal/finanzas/cheques/captura-liquidacion",
                new { viatico.IdCheque, SaldoActual = viatico.SaldoChequeActual, viatico.IdLiquidacion, Tipo = "VIATICO_BODEGA" }, ct);
            if (publicado is null)
                logger.LogWarning("El ERP no confirmó el aviso del viático de Bodega {IdLiquidacion}.", viatico.IdLiquidacion);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("El viático de Bodega {IdLiquidacion} se registró y el ERP no pudo recibir el aviso.", viatico.IdLiquidacion);
        }

        return Ok(ApiResponse<ViaticoBodegaRegistrado>.Ok(viatico, mensaje));
    }
}
