using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(Policy = Ver)]
[Route("api/finanzas/liquidaciones/viaticos-bodega/reportes-parciales")]
public sealed class ReportesParcialesBodegaController(IConsultasCheques cheques,
    IAuthorizationService autorizacion, ContextoOperacion contexto) : ControllerBase
{
    internal const string Ver = "VerReportesParcialesBodega";
    internal const string ConsultaGlobal = "ConsultarTodosLosReportesParcialesBodega";
    internal const string ExportacionGlobal = "ExportarTodosLosReportesParcialesBodega";
    internal const string Operador = "OperarParcialesBodega";

    internal const string VerReportes = ChequesController.VerReportes;
    internal static readonly string[] PermisosRevision = [
        ListadosLiquidacionesController.BodegaGerencia, ListadosLiquidacionesController.BodegaFinanzas, ChequesController.ValidarCierres
    ];
    internal static readonly string[] PermisosOperador = [
        FacturaSatBusquedaController.CrearBodega, "finanzas.liquidaciones.viaticos-bodega.cierres-cheque"
    ];

    [HttpGet]
    public async Task<IActionResult> Consultar([FromQuery] ConsultaReportesParciales consulta, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        if (consulta.FechaFacturaInicio?.Date > consulta.FechaFacturaFin?.Date)
            return BadRequest(ApiResponse<object>.Fail("La fecha inicial no puede ser posterior a la final."));
        if (consulta.EstadoRevision is not (null or "TODOS" or "PENDIENTE_REVISION" or "REVISION_FINALIZADA"))
            return BadRequest(ApiResponse<object>.Fail("El estado de revisión no es válido."));

        var global = (await autorizacion.AuthorizeAsync(User, ConsultaGlobal)).Succeeded;
        var exportar = (await autorizacion.AuthorizeAsync(User, ExportacionGlobal)).Succeeded;
        var operador = (await autorizacion.AuthorizeAsync(User, Operador)).Succeeded;
        var reporte = await cheques.ReportesParcialesAsync(consulta, contexto.UsuarioId.Value, global, exportar, operador, ct);
        return Ok(ApiResponse<CatalogoPagina<ReporteParcialBodega>>.Ok(reporte, "Reporte por parcial."));
    }
}
