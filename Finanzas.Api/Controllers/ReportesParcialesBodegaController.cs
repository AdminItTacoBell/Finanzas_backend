using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Finanzas.Infrastructure.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(Policy = Ver)]
[Route("api/finanzas/liquidaciones/viaticos-bodega")]
public sealed class ReportesParcialesBodegaController(IConsultasCheques cheques, IParcialesBodega parciales,
    IAuthorizationService autorizacion, ContextoOperacion contexto, ErpInternalApiClient erp,
    ILogger<ReportesParcialesBodegaController> logger) : ControllerBase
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

    [HttpGet("reportes-parciales")]
    public async Task<IActionResult> Consultar([FromQuery] ConsultaReportesParciales consulta, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        if (consulta.FechaFacturaInicio?.Date > consulta.FechaFacturaFin?.Date)
            return BadRequest(ApiResponse<object>.Fail("La fecha inicial no puede ser posterior a la final."));
        if (consulta.EstadoRevision is not (null or "TODOS" or "PENDIENTE_REVISION" or "REVISION_FINALIZADA"))
            return BadRequest(ApiResponse<object>.Fail("El estado de revisión no es válido."));

        var alcance = await ResolverAlcanceAsync();
        var reporte = await cheques.ReportesParcialesAsync(consulta, alcance.Usuario, alcance.ConsultaGlobal, alcance.ExportacionGlobal,
            alcance.Operador, ct);
        return Ok(ApiResponse<CatalogoPagina<ReporteParcialBodega>>.Ok(reporte, "Reporte por parcial."));
    }

    [HttpGet("parciales-cheques")]
    public Task<IActionResult> Cheques(CancellationToken ct) => EjecutarAsync(async alcance =>
        Ok(ApiResponse<IReadOnlyList<ChequeParcialBodega>>.Ok(await parciales.ChequesAsync(alcance, ct), "Cheques disponibles.")));

    [HttpGet("cheques/{idCheque:int}/parciales")]
    public Task<IActionResult> ConsultarCheque(int idCheque, CancellationToken ct) => EjecutarAsync(async alcance =>
        Ok(ApiResponse<ParcialesBodega>.Ok(await parciales.ConsultarAsync(idCheque, alcance, ct), "Parciales del cheque.")));

    [HttpGet("cheques/{idCheque:int}/parciales/{numeroParcial:int}/excel")]
    public Task<IActionResult> Excel(int idCheque, int numeroParcial, CancellationToken ct) => EjecutarAsync(async alcance =>
    {
        var datos = await parciales.ConsultarAsync(idCheque, alcance, ct);
        if (!datos.PuedeExportar)
            throw new UnauthorizedAccessException("No tienes permiso para descargar los parciales de este cheque.");
        var parcial = datos.Parciales.SingleOrDefault(x => x.NumeroParcial == numeroParcial)
            ?? throw new KeyNotFoundException("No existe ese parcial para el cheque seleccionado.");
        return File(ExcelParcialBodega.Generar(datos.NumeroCheque, parcial), ExcelParcialBodega.TipoContenido,
            $"Parcial_{numeroParcial}_Cheque_{idCheque}.xlsx");
    });

    [HttpPost("cheques/{idCheque:int}/parciales/finalizar-captura")]
    [Authorize(Policy = Operador)]
    public Task<IActionResult> FinalizarCaptura(int idCheque, FinalizarParcialBodega solicitud, CancellationToken ct) =>
        EjecutarAsync(async alcance =>
        {
            var captura = await parciales.FinalizarAsync(idCheque, solicitud, alcance, contexto, ct);
            if (captura.Cambiada)
                await NotificarCapturaAsync(idCheque, captura.Estado.ParcialActual, ct);
            return Ok(ApiResponse<ParcialesBodega>.Ok(captura.Estado,
                "Captura finalizada. Las aprobaciones continúan su flujo normal."));
        });

    private async Task<AlcanceParcialesBodega> ResolverAlcanceAsync() => new(contexto.UsuarioId!.Value,
        (await autorizacion.AuthorizeAsync(User, ConsultaGlobal)).Succeeded,
        (await autorizacion.AuthorizeAsync(User, ExportacionGlobal)).Succeeded,
        (await autorizacion.AuthorizeAsync(User, Operador)).Succeeded);

    private async Task<IActionResult> EjecutarAsync(Func<AlcanceParcialesBodega, Task<IActionResult>> operacion)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            return await operacion(await ResolverAlcanceAsync());
        }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, ApiResponse<object>.Fail(ex.Message)); }
        catch (KeyNotFoundException ex) { return NotFound(ApiResponse<object>.Fail(ex.Message)); }
        catch (ArgumentException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
        catch (InvalidOperationException ex) { return Conflict(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task NotificarCapturaAsync(int idCheque, int parcialActual, CancellationToken ct)
    {
        try
        {
            var respuesta = await erp.NotificarAsync<object>("api/internal/finanzas/viaticos-bodega/parcial-captura-finalizada",
                new { idCheque, parcialActual }, ct);
            if (respuesta is null)
                logger.LogWarning("La captura del cheque {IdCheque} quedó guardada y el ERP no confirmó el aviso.", idCheque);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("La captura del cheque {IdCheque} quedó guardada y el ERP no está disponible para el aviso.", idCheque);
        }
    }
}
