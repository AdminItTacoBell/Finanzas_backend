using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Route("api/finanzas/liquidaciones/viaticos-oficina")]
public sealed class CapturaViaticosOficinaController(ICapturaViaticosOficina captura, ContextoOperacion contexto) : ControllerBase
{
    internal const string RegistrarRecibo = "finanzas.liquidaciones.viaticos-oficina.documento-no-fiscal";

    [HttpPost]
    [Authorize(Policy = FacturaSatBusquedaController.CrearOficina)]
    public Task<IActionResult> RegistrarFactura(CapturaFacturasOficina solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarFacturasAsync(solicitud, contexto, ct), "Liquidación registrada correctamente.");

    [HttpPost("documento-no-fiscal")]
    [Authorize(Policy = RegistrarRecibo)]
    public Task<IActionResult> RegistrarDocumento(CapturaRecibosOficina solicitud, CancellationToken ct) =>
        RegistrarAsync(() => captura.RegistrarRecibosAsync(solicitud, contexto, ct), "Documento(s) no fiscal(es) registrado(s) correctamente.");

    private async Task<IActionResult> RegistrarAsync(Func<Task<CapturaOficinaRegistrada>> registrar, string mensaje)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            return Ok(ApiResponse<CapturaOficinaRegistrada>.Ok(await registrar(), mensaje));
        }
        catch (Exception ex) when (ex is CapturaOficinaInvalidaException or FacturaSatNoDisponibleException)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
    }
}
