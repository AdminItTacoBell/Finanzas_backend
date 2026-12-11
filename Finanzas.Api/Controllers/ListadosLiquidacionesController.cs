using System.ComponentModel.DataAnnotations;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/liquidaciones")]
public sealed class ListadosLiquidacionesController(
    IListadosLiquidaciones listados, ICuentasContables cuentas, IConsultasCheques cheques, IEscriturasCheques escriturasCheques,
    ContextoOperacion contexto, IAuthorizationService autorizacion) : ControllerBase
{
    internal const string CajaGerencia = "finanzas.liquidaciones.caja-chica-restaurante.aprobar-jefe";
    internal const string CajaFinanzas = "finanzas.liquidaciones.caja-chica-restaurante.aprobar-finanzas";
    internal const string OficinaPropias = "finanzas.liquidaciones.viaticos-oficina.mis-liquidaciones";
    internal const string OficinaGerencia = "finanzas.liquidaciones.viaticos-oficina.aprobar-jefe";
    internal const string OficinaFinanzas = "finanzas.liquidaciones.viaticos-oficina.aprobar-finanzas";
    internal const string BodegaPropias = "finanzas.liquidaciones.viaticos-bodega.mis-liquidaciones";
    internal const string BodegaGerencia = "finanzas.liquidaciones.viaticos-bodega.aprobar-jefe";
    internal const string BodegaFinanzas = "finanzas.liquidaciones.viaticos-bodega.aprobar-finanzas";
    internal const string BodegaCierres = "finanzas.liquidaciones.viaticos-bodega.cierres-cheque";
    internal const string VerContextoOficina = "VerContextoViaticosOficina";
    private const int MaximoComprobante = 10 * 1024 * 1024;

    [HttpGet("viaticos-oficina/contexto-creacion")]
    [HttpGet("viaticos-oficina/bootstrap")]
    [Authorize(Policy = VerContextoOficina)]
    public async Task<IActionResult> ContextoOficina([FromQuery] int? idPais, CancellationToken ct)
    {
        var datos = await listados.ContextoOficinaAsync(idPais, ct);
        return datos is null ? BadRequest(ApiResponse<object>.Fail("No existe un tipo de liquidación activo para Viáticos Oficina."))
            : Ok(ApiResponse<ContextoCreacionOficina>.Ok(datos));
    }

    [HttpPost("viaticos-bodega/cierres-cheque")]
    [Authorize(Policy = BodegaCierres)]
    [RequestSizeLimit(MaximoComprobante)]
    public async Task<IActionResult> EnviarCierre([FromForm] CierreChequeFormulario solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();

        ComprobanteCierreEntrada? comprobante = null;
        if (solicitud.ComprobanteArchivo is { } archivo)
        {
            if (archivo.Length <= 0)
                return BadRequest(ApiResponse<object>.Fail("Debes seleccionar una imagen de comprobante válida."));
            if (archivo.Length > MaximoComprobante)
                return BadRequest(ApiResponse<object>.Fail("La imagen del comprobante no puede exceder 10 MB."));
            if (Path.GetExtension(archivo.FileName).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png"))
                return BadRequest(ApiResponse<object>.Fail("El comprobante debe subirse como imagen JPG o PNG."));
            using var memoria = new MemoryStream((int)archivo.Length);
            await archivo.CopyToAsync(memoria, ct);
            comprobante = new ComprobanteCierreEntrada(archivo.FileName, memoria.ToArray());
        }

        try
        {
            var cierre = await escriturasCheques.EnviarCierreAsync(new EnviarCierreCheque(solicitud.IdCheque, solicitud.MontoDepositado,
                solicitud.FechaDeposito, solicitud.Observaciones, comprobante), contexto, ct);
            return Ok(ApiResponse<CierreChequeEnviado>.Ok(cierre, "Cierre de cheque enviado correctamente."));
        }
        catch (EscrituraChequeInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    public sealed class CierreChequeFormulario
    {
        [Required] public int IdCheque { get; init; }
        [Required] public decimal MontoDepositado { get; init; }
        public DateTime? FechaDeposito { get; init; }
        public string? Observaciones { get; init; }
        public IFormFile? ComprobanteArchivo { get; init; }
    }

    [HttpGet("viaticos-bodega/cheques-asignados")]
    [Authorize(Policy = BodegaCierres)]
    public Task<IActionResult> ChequesAsignados(CancellationToken ct) =>
        ConsultarChequesAsignadosAsync(false, ct);

    [HttpGet("viaticos-bodega/cierres-cheque")]
    [Authorize(Policy = BodegaCierres)]
    public Task<IActionResult> ChequesPendientesCierre(CancellationToken ct) =>
        ConsultarChequesAsignadosAsync(true, ct);

    [HttpGet("viaticos-bodega/cierres-cheque/{idCheque:int}/comprobante-url")]
    [Authorize(Policy = BodegaCierres)]
    public async Task<IActionResult> ComprobanteCierre(int idCheque, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        var comprobante = await cheques.ComprobanteBodegaAsync(idCheque, contexto.UsuarioId.Value, ct);
        return comprobante is null ? NotFound(ApiResponse<object>.Fail("Comprobante no encontrado."))
            : Ok(ApiResponse<ComprobanteCierreCheque>.Ok(comprobante));
    }

    private Task<IActionResult> ConsultarChequesAsignadosAsync(bool soloCierresPendientes, CancellationToken ct) =>
        contexto.UsuarioId is > 0
            ? ConsultarAsync(() => cheques.ChequesAsignadosBodegaAsync(contexto.UsuarioId.Value, soloCierresPendientes, ct))
            : Task.FromResult<IActionResult>(Forbid());

    [HttpGet("viaticos-oficina/cuentas-contables")]
    [Authorize(Policy = OficinaFinanzas)]
    public Task<IActionResult> CuentasOficina(CancellationToken ct) =>
        ConsultarAsync(() => cuentas.SeleccionarCuentasOficinaAsync(ct));

    [HttpGet("viaticos-bodega/cuentas-contables")]
    [Authorize(Policy = BodegaFinanzas)]
    public Task<IActionResult> CuentasBodega([FromQuery] int idUbicacion, CancellationToken ct) =>
        ConsultarAsync(() => cuentas.SeleccionarCuentasBodegaAsync(idUbicacion, ct));
    internal const string OficinaExpediente = "VerExpedienteViaticoOficina";
    internal const string BodegaExpediente = "VerExpedienteViaticoBodega";

    [HttpGet("viaticos-oficina/reintegros")]
    [Authorize(Policy = CuentasBancariasController.Reintegros)]
    public Task<IActionResult> ReintegrosOficina([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? searchTerm = null, [FromQuery] string? estadoReintegro = null, CancellationToken ct = default) =>
        ConsultarAsync(() => listados.ReintegrosOficinaAsync(page, pageSize, searchTerm, estadoReintegro, ct));

    [HttpGet("viaticos-oficina/{id:int}")]
    [Authorize(Policy = OficinaExpediente)]
    public async Task<IActionResult> ConsultarOficina(int id, CancellationToken ct)
    {
        if (!contexto.UsuarioId.HasValue)
            return Unauthorized();
        var expediente = await listados.ExpedienteOficinaAsync(id, ct);
        return expediente is null
            ? NotFound(ApiResponse<ViaticoOficinaExpediente>.Fail("Liquidación no encontrada."))
            : Ok(ApiResponse<ViaticoOficinaExpediente>.Ok(expediente));
    }

    [HttpGet("viaticos-bodega/expediente/{idLiquidacion:int}")]
    [Authorize(Policy = BodegaExpediente)]
    public async Task<IActionResult> ConsultarBodega(int idLiquidacion, CancellationToken ct)
    {
        if (!contexto.UsuarioId.HasValue)
            return Unauthorized();
        var expedientes = await listados.ExpedientesBodegaAsync([idLiquidacion], ct);
        return expedientes.Count == 0 ? NotFound() : Ok(ApiResponse<ViaticoBodegaExpediente>.Ok(expedientes[0]));
    }

    [HttpPost("viaticos-bodega/expedientes-por-ids")]
    public async Task<IActionResult> ConsultarBodegaPorIds([FromBody] IReadOnlyList<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return Ok(ApiResponse<IReadOnlyList<ViaticoBodegaExpediente>>.Ok([]));
        if (!(await autorizacion.AuthorizeAsync(User, BodegaExpediente)).Succeeded)
            return Forbid();
        return await ConsultarAsync(() => listados.ExpedientesBodegaAsync(ids, ct));
    }

    [HttpGet("caja-chica-restaurante/pendientes-gerente")]
    [Authorize(Policy = CajaGerencia)]
    public Task<IActionResult> CajaGerente([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        ConsultarAsync(() => listados.CajaChicaAsync(BandejaLiquidacion.Gerencia,
            filtro with { EstadoActual = null, IdUbicacion = null, NombreSolicitante = null }, ct));

    [HttpGet("caja-chica-restaurante/pendientes-finanzas")]
    [Authorize(Policy = CajaFinanzas)]
    public Task<IActionResult> CajaRevisionFinanzas([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        ConsultarAsync(() => listados.CajaChicaAsync(BandejaLiquidacion.Finanzas, filtro, ct));

    [HttpGet("viaticos-oficina/mis-liquidaciones")]
    [HttpGet("viaticos-oficina/mis-viaticos")]
    [Authorize(Policy = OficinaPropias)]
    public Task<IActionResult> OficinaSolicitante([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        OficinaAsync(BandejaLiquidacion.Propias, filtro, ct);

    [HttpGet("viaticos-oficina/pendientes-gerente")]
    [HttpGet("viaticos-oficina/aprobaciones-pendientes")]
    [Authorize(Policy = OficinaGerencia)]
    public Task<IActionResult> OficinaGerente([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        OficinaAsync(BandejaLiquidacion.Gerencia, filtro, ct);

    [HttpGet("viaticos-oficina/pendientes-finanzas")]
    [HttpGet("viaticos-oficina/validacion-financiera")]
    [Authorize(Policy = OficinaFinanzas)]
    public Task<IActionResult> OficinaRevisionFinanzas([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        OficinaAsync(BandejaLiquidacion.Finanzas, filtro, ct);

    [HttpGet("viaticos-bodega/mis-liquidaciones")]
    [Authorize(Policy = BodegaPropias)]
    public Task<IActionResult> BodegaSolicitante([FromQuery] FiltroBodega filtro, CancellationToken ct)
    {
        if (filtro.FechaFacturaInicio?.Date > filtro.FechaFacturaFin?.Date
            || filtro.FechaRegistroInicio?.Date > filtro.FechaRegistroFin?.Date)
            return Task.FromResult<IActionResult>(BadRequest(ApiResponse<object>.Fail("La fecha inicial no puede ser mayor que la fecha final.")));
        return ConsultarAsync(() => listados.BodegaAsync(filtro, ct));
    }

    [HttpGet("viaticos-bodega/pendientes-gerente")]
    [Authorize(Policy = BodegaGerencia)]
    public Task<IActionResult> BodegaGerente([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        ConsultarAsync(() => listados.RevisarBodegaAsync(
            BandejaLiquidacion.Gerencia, PaginacionBodega(filtro) with { NombreSolicitante = null }, ct));

    [HttpGet("viaticos-bodega/pendientes-finanzas")]
    [Authorize(Policy = BodegaFinanzas)]
    public Task<IActionResult> BodegaRevisionFinanzas([FromQuery] FiltroLiquidacion filtro, CancellationToken ct) =>
        ConsultarAsync(() => listados.RevisarBodegaAsync(BandejaLiquidacion.Finanzas, PaginacionBodega(filtro), ct));

    private FiltroLiquidacion PaginacionBodega(FiltroLiquidacion filtro) =>
        Request.Query.ContainsKey("pageSize") ? filtro : filtro with { PageSize = 20 };

    private Task<IActionResult> OficinaAsync(BandejaLiquidacion bandeja, FiltroLiquidacion filtro, CancellationToken ct) =>
        ConsultarAsync(() => listados.OficinaAsync(bandeja, contexto.UsuarioId!.Value, filtro, ct));

    private async Task<IActionResult> ConsultarAsync<T>(Func<Task<T>> consulta)
    {
        if (!contexto.UsuarioId.HasValue)
            return Unauthorized(ApiResponse<object>.Fail("La sesión no es válida."));
        return Ok(ApiResponse<T>.Ok(await consulta()));
    }
}
