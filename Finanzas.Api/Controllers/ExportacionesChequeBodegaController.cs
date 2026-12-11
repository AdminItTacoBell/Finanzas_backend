using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(Policy = Descargar)]
[Route("api/finanzas/liquidaciones/viaticos-bodega/cheques")]
public sealed class ExportacionesChequeBodegaController(IExportacionesChequeBodega consultas, ContextoOperacion contexto) : ControllerBase
{
    internal const string Descargar = "DescargarReportesChequeBodega";

    [HttpGet("{idCheque:int}/reporte-facturas")]
    public Task<IActionResult> ReporteFacturas(int idCheque, CancellationToken ct) => ExportarAsync(idCheque, false, ct);

    [HttpGet("{idCheque:int}/carga-gp")]
    public Task<IActionResult> CargaGp(int idCheque, CancellationToken ct) => ExportarAsync(idCheque, true, ct);

    private async Task<IActionResult> ExportarAsync(int idCheque, bool cargaGp, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var datos = await consultas.LeerExportacionAsync(idCheque, contexto.UsuarioId.Value, cargaGp, ct);
            if (datos is null)
                return NotFound(ApiResponse<object>.Fail("Cheque no encontrado."));
            var archivo = cargaGp ? ExportacionesChequeBodega.CargaGp(datos) : ExportacionesChequeBodega.ReporteFacturas(datos);
            return File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }
}
