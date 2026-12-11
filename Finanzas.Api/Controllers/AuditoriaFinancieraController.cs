using Finanzas.Application.Auditoria;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/auditoria")]
public sealed class AuditoriaFinancieraController(IAuditoriaFinancieraService auditoria) : ControllerBase
{
    internal const string Ver = "finanzas.auditoria.ver";
    internal const string ExportarPermiso = "finanzas.auditoria.exportar";
    private const string Operaciones = "OPERACIONES";
    private const string Liquidaciones = "LIQUIDACIONES";

    [HttpGet]
    [Authorize(Policy = Ver)]
    public Task<IActionResult> Listar([FromQuery] FiltroAuditoria filtro, CancellationToken ct) =>
        ConsultarAsync(filtro, filtro.Page, filtro.PageSize, 90, ct);

    [HttpGet("exportar")]
    [Authorize(Policy = ExportarPermiso)]
    public Task<IActionResult> Exportar([FromQuery] FiltroAuditoria filtro, CancellationToken ct) =>
        ConsultarAsync(filtro, 1, 5000, 366, ct);

    [HttpGet("filtros")]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Filtros([FromQuery] string origen = Operaciones, CancellationToken ct = default)
    {
        var normalizado = origen.Trim().ToUpperInvariant();
        if (normalizado is not (Operaciones or Liquidaciones))
            return BadRequest(ApiResponse<object>.Fail("Selecciona un origen de auditoría válido."));
        return Ok(ApiResponse<AuditoriaFinancieraFilterOptionsResponse>.Ok(await auditoria.GetFilterOptionsAsync(normalizado, ct)));
    }

    [HttpGet("{id:long}")]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Detalle(long id, [FromQuery] string origen = Operaciones, CancellationToken ct = default)
    {
        var normalizado = origen.Trim().ToUpperInvariant();
        if (normalizado is not (Operaciones or Liquidaciones or AuditoriaFinancieraOrigen.CuentasContables or AuditoriaFinancieraOrigen.OperacionesFinanzas))
            return BadRequest(ApiResponse<object>.Fail("Selecciona un origen de auditoría válido."));
        var resultado = await auditoria.GetDetailAsync(id, normalizado, ct);
        return resultado is null
            ? NotFound(ApiResponse<object>.Fail("No existe un evento de auditoría con el identificador solicitado."))
            : Ok(ApiResponse<AuditoriaFinancieraDetailResponse>.Ok(resultado));
    }

    private async Task<IActionResult> ConsultarAsync(FiltroAuditoria filtro, int page, int pageSize, int maximoDias, CancellationToken ct)
    {
        var origen = filtro.Origen.Trim().ToUpperInvariant();
        if (origen is not (Operaciones or Liquidaciones))
            return BadRequest(ApiResponse<object>.Fail("Selecciona un origen de auditoría válido."));

        const int diferenciaGuatemala = 6;
        var hasta = (filtro.FechaHasta ?? DateTime.UtcNow.AddHours(-diferenciaGuatemala)).Date;
        var desde = (filtro.FechaDesde ?? hasta.AddDays(-6)).Date;
        if (desde > hasta || hasta >= DateTime.MaxValue.Date || (hasta - desde).TotalDays > maximoDias)
            return BadRequest(ApiResponse<object>.Fail($"Selecciona un rango de fechas válido de hasta {maximoDias} días."));
        var consulta = new AuditoriaFinancieraQuery(page, pageSize, origen, desde.AddHours(diferenciaGuatemala),
            hasta.AddDays(1).AddHours(diferenciaGuatemala), filtro.Modulo, filtro.Entidad, filtro.Accion,
            filtro.UsuarioAccion, filtro.IdRegistro, filtro.Search);
        return Ok(ApiResponse<object>.Ok(await auditoria.GetPageAsync(consulta, ct)));
    }

    public sealed class FiltroAuditoria
    {
        public int Page { get; init; } = 1;
        public int PageSize { get; init; } = 25;
        public string Origen { get; init; } = Operaciones;
        public DateTime? FechaDesde { get; init; }
        public DateTime? FechaHasta { get; init; }
        public string? Modulo { get; init; }
        public string? Entidad { get; init; }
        public string? Accion { get; init; }
        public int? UsuarioAccion { get; init; }
        public string? IdRegistro { get; init; }
        public string? Search { get; init; }
    }
}
