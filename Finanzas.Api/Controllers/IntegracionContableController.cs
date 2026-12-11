using System.ComponentModel.DataAnnotations;
using Finanzas.Application.Common;
using Finanzas.Application.IntegracionContable;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/integracion-contable")]
public sealed class IntegracionContableController(IIntegracionContableService lotes, ContextoOperacion solicitud,
    ErpInternalApiClient erp, ILogger<IntegracionContableController> logger) : ControllerBase
{
    internal const string Ver = "finanzas.integracion-contable.ver";
    internal const string Crear = "finanzas.integracion-contable.crear";
    internal const string Editar = "finanzas.integracion-contable.editar";
    internal const string Estado = "finanzas.integracion-contable.estado";

    [HttpGet]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Listar([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] DateTime? fechaInicio = null, [FromQuery] DateTime? fechaFin = null, [FromQuery] int? estadoIntegracion = null,
        [FromQuery] string? searchTerm = null, CancellationToken ct = default)
    {
        if (fechaInicio?.Date > fechaFin?.Date)
            return BadRequest(ApiResponse<object>.Fail("La fecha inicial no puede ser mayor que la fecha final."));
        var datos = await lotes.GetPageAsync(page, pageSize, fechaInicio, fechaFin, estadoIntegracion, searchTerm, ct);
        return Ok(ApiResponse<object>.Ok(datos));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Detalle(int id, CancellationToken ct)
    {
        var resultado = await lotes.GetByIdAsync(id, ct);
        return resultado is null
            ? NotFound(ApiResponse<object>.Fail("El lote de integración contable no existe."))
            : Ok(ApiResponse<IntegracionContableLoteDetalleResponse>.Ok(resultado));
    }

    [HttpPost]
    [Authorize(Policy = Crear)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public Task<IActionResult> Registrar([FromForm] CargaLoteContable entrada, CancellationToken ct) =>
        CambiarAsync(async () => await lotes.CreateAsync(new(entrada.NumeroLote,
            entrada.ArchivoExcel!.FileName, await LeerAsync(entrada.ArchivoExcel, ct), entrada.OrigenIntegracion), solicitud.UsuarioId, ct), ct);

    [HttpPost("{id:int}/reemplazar-excel")]
    [Authorize(Policy = Editar)]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public Task<IActionResult> ReemplazarExcel(int id, [FromForm] ArchivoLoteContable entrada, CancellationToken ct) =>
        CambiarAsync(async () => await lotes.ReemplazarExcelAsync(id, entrada.ArchivoExcel!.FileName,
            await LeerAsync(entrada.ArchivoExcel, ct), solicitud.UsuarioId, ct), ct);

    [HttpPost("{id:int}/reenviar")]
    [Authorize(Policy = Editar)]
    public Task<IActionResult> Reenviar(int id, CancellationToken ct) =>
        CambiarAsync(() => lotes.ReenviarAsync(id, solicitud.UsuarioId, ct), ct);

    [HttpPatch("{id:int}/inhabilitar")]
    [Authorize(Policy = Estado)]
    public Task<IActionResult> Inhabilitar(int id, IntegracionContableInhabilitarRequest entrada, CancellationToken ct) =>
        CambiarAsync(() => lotes.InhabilitarAsync(id, entrada, solicitud.UsuarioId, ct), ct);

    private async Task<IActionResult> CambiarAsync(Func<Task<IntegracionContableLoteDetalleResponse>> operar, CancellationToken ct)
    {
        if (!solicitud.UsuarioId.HasValue)
            return Unauthorized(ApiResponse<object>.Fail("La sesión no es válida."));

        IntegracionContableLoteDetalleResponse resultado;
        try
        {
            resultado = await operar();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("El lote de integración contable no existe o está inhabilitado."));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }

        try
        {
            await erp.PostAsync<object>("api/internal/finanzas/alertas/cargas-contables", new { }, ct);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("El lote {Id} cambió. El ERP no pudo publicar la actualización del indicador.", resultado.IdIntegracionContableLote);
        }
        return Ok(ApiResponse<IntegracionContableLoteDetalleResponse>.Ok(resultado));
    }

    private static async Task<byte[]> LeerAsync(IFormFile archivo, CancellationToken ct)
    {
        if (archivo.Length is <= 0 or > 20 * 1024 * 1024)
            throw new InvalidOperationException("Selecciona una plantilla Excel de hasta 20 MB.");
        await using var flujo = archivo.OpenReadStream();
        var contenido = new byte[(int)archivo.Length];
        await flujo.ReadExactlyAsync(contenido, ct);
        return contenido;
    }

    public class ArchivoLoteContable
    {
        [Required] public IFormFile? ArchivoExcel { get; init; }
    }

    public sealed class CargaLoteContable : ArchivoLoteContable
    {
        [Required, StringLength(50)] public string NumeroLote { get; init; } = "";
        [StringLength(30)] public string? OrigenIntegracion { get; init; }
    }
}
