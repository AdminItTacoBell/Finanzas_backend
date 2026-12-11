using System.Security.Claims;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/cheques")]
public sealed class ChequesController(IConsultasCheques cheques, IEscriturasCheques escrituras) : ControllerBase
{
    internal const string Ver = "finanzas.administracion-cheques.ver";
    internal const string Crear = "finanzas.administracion-cheques.crear";
    internal const string Editar = "finanzas.administracion-cheques.editar";
    internal const string CorregirPeriodo = "finanzas.administracion-cheques.corregir-periodo";
    internal const string ValidarCierres = "finanzas.validacion-cierres-cheque.ver";
    internal const string AprobarCierre = "finanzas.validacion-cierres-cheque.validar";
    internal const string RechazarCierre = "finanzas.validacion-cierres-cheque.rechazar";
    internal const string VerReportes = "finanzas.liquidaciones.viaticos-bodega.reportes-cheques";
    internal const string SeleccionarContexto = "SeleccionarContextoCheques";

    [HttpPost]
    [Authorize(Policy = Crear)]
    public Task<ActionResult> CrearCheque(EdicionCheque solicitud, CancellationToken ct) =>
        EjecutarCambioAsync(contexto => escrituras.CrearAsync(solicitud, contexto, ct),
            "Cheque creado correctamente.", "cheque");

    [HttpPost("cierres/{idCierre:int}/validar")]
    [Authorize(Policy = AprobarCierre)]
    public Task<ActionResult> Validar(int idCierre, ResolverCierreCheque solicitud, CancellationToken ct) =>
        ResolverCierreAsync(idCierre, true, solicitud, ct);

    [HttpPost("cierres/{idCierre:int}/rechazar")]
    [Authorize(Policy = RechazarCierre)]
    public Task<ActionResult> Rechazar(int idCierre, ResolverCierreCheque solicitud, CancellationToken ct) =>
        ResolverCierreAsync(idCierre, false, solicitud, ct);

    private async Task<ActionResult> ResolverCierreAsync(int idCierre, bool validar, ResolverCierreCheque solicitud, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario) || usuario <= 0)
            return Unauthorized();
        try
        {
            var contexto = new ContextoOperacion(usuario, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier);
            var cierre = await escrituras.ResolverCierreAsync(idCierre, validar, solicitud, contexto, ct);
            return cierre is null ? NotFound(ApiResponse<CierreChequeListado>.Fail("Cierre de cheque no encontrado."))
                : Ok(ApiResponse<CierreChequeListado>.Ok(cierre, validar ? "Cierre validado correctamente." : "Cierre rechazado correctamente."));
        }
        catch (EscrituraChequeInvalidaException ex)
        {
            return BadRequest(ApiResponse<CierreChequeListado>.Fail(ex.Message, new ApiError("cierre", ex.Message)));
        }
    }

    [HttpGet("contexto")]
    [Authorize(Policy = SeleccionarContexto)]
    public async Task<ActionResult> Contexto([FromQuery] int? idPais, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var idUsuario) || idUsuario <= 0)
            return Unauthorized();
        return Ok(ApiResponse<ContextoCheques>.Ok(await cheques.ContextoAsync(idUsuario, idPais, ct),
            "Solicitud completada correctamente."));
    }

    [HttpGet]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Listar([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null,
        [FromQuery] string? estadoCheque = null, [FromQuery] int? idTipoLiquidacion = null, [FromQuery] int? idPais = null,
        CancellationToken ct = default)
    {
        if (idPais is null or <= 0)
            return BadRequest(ApiResponse<CatalogoPagina<ChequeListado>>.Fail("Selecciona un país para consultar cheques."));
        var resultado = await cheques.ListarAsync(new ConsultaCheques(page, pageSize, searchTerm, estadoCheque, idTipoLiquidacion, idPais.Value), ct);
        return Ok(ApiResponse<CatalogoPagina<ChequeListado>>.Ok(resultado, "Solicitud completada correctamente."));
    }

    [HttpGet("cierres")]
    [Authorize(Policy = ValidarCierres)]
    public async Task<ActionResult> Cierres([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null,
        [FromQuery] string? estadoCierre = null, [FromQuery] int? idPais = null, CancellationToken ct = default)
    {
        if (idPais is null or <= 0)
            return BadRequest(ApiResponse<CatalogoPagina<CierreChequeListado>>.Fail("Selecciona un país para consultar cierres de cheques."));
        var resultado = await cheques.CierresAsync(new ConsultaCierresCheque(page, pageSize, searchTerm, estadoCierre, idPais.Value), ct);
        return Ok(ApiResponse<CatalogoPagina<CierreChequeListado>>.Ok(resultado, "Solicitud completada correctamente."));
    }

    [HttpPost("{idCheque:int}/extender-plazo-registro")]
    [Authorize(Policy = Editar)]
    public Task<ActionResult> ExtenderPlazo(int idCheque, ExtensionPlazoCheque solicitud, CancellationToken ct) =>
        EjecutarCambioAsync(contexto => escrituras.ExtenderPlazoAsync(idCheque, solicitud, contexto, ct),
            "Plazo de registro extendido correctamente.", "fechaLimiteRegistro");

    [HttpPost("{idCheque:int}/corregir-periodo")]
    [Authorize(Policy = CorregirPeriodo)]
    public Task<ActionResult> Corregir(int idCheque, CorreccionPeriodoCheque solicitud, CancellationToken ct) =>
        EjecutarCambioAsync(contexto => escrituras.CorregirPeriodoAsync(idCheque, solicitud, contexto, ct),
            "Periodo del cheque corregido correctamente.", "fechaVencimiento");

    [HttpPut("{idCheque:int}")]
    [Authorize(Policy = Editar)]
    public Task<ActionResult> Actualizar(int idCheque, EdicionCheque solicitud, CancellationToken ct) =>
        EjecutarCambioAsync(contexto => escrituras.EditarAsync(idCheque, solicitud, contexto, ct),
            "Cheque actualizado correctamente.", "cheque");

    private async Task<ActionResult> EjecutarCambioAsync(Func<ContextoOperacion, Task<ChequeListado?>> modificar,
        string mensajeExito, string campoError)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario) || usuario <= 0)
            return Unauthorized();

        try
        {
            var contexto = new ContextoOperacion(usuario, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier);
            var resultado = await modificar(contexto);
            return resultado is null
                ? NotFound(ApiResponse<ChequeListado>.Fail("Cheque no encontrado."))
                : Ok(ApiResponse<ChequeListado>.Ok(resultado, mensajeExito));
        }
        catch (EscrituraChequeInvalidaException ex)
        {
            return BadRequest(ApiResponse<ChequeListado>.Fail(ex.Message, new ApiError(campoError, ex.Message)));
        }
    }

    [HttpGet("reportes")]
    [Authorize(Policy = VerReportes)]
    public async Task<ActionResult> Reportes([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? searchTerm = null,
        [FromQuery] string? estadoCierre = null, [FromQuery] DateTime? fechaFacturaInicio = null,
        [FromQuery] DateTime? fechaFacturaFin = null, [FromQuery] string? nombreLiquidador = null,
        [FromQuery] int? idDepartamento = null, CancellationToken ct = default)
    {
        if (fechaFacturaInicio.HasValue && fechaFacturaFin.HasValue && fechaFacturaInicio.Value.Date > fechaFacturaFin.Value.Date)
            return BadRequest(ApiResponse<CatalogoPagina<CierreChequeListado>>.Fail(
                "La fecha inicial no puede ser mayor que la fecha final.", new ApiError("fechaFacturaInicio", "Revisa el rango de fecha de factura.")));
        var resultado = await cheques.ReportesAsync(new ConsultaReportesCheque(page, pageSize, searchTerm, estadoCierre,
            fechaFacturaInicio, fechaFacturaFin, nombreLiquidador, idDepartamento), ct);
        return Ok(ApiResponse<CatalogoPagina<CierreChequeListado>>.Ok(resultado, "Reportes de cheques consultados correctamente."));
    }

    [HttpGet("cierres/{idCierreCheque:int}/comprobante-url")]
    [Authorize(Policy = ValidarCierres)]
    public async Task<ActionResult> Comprobante(int idCierreCheque, CancellationToken ct)
    {
        var comprobante = await cheques.ComprobanteAsync(idCierreCheque, ct);
        return comprobante is null
            ? NotFound(ApiResponse<ComprobanteCierreCheque>.Fail("Comprobante no encontrado.",
                new ApiError("comprobante", "No existe un comprobante disponible para este cierre.")))
            : Ok(ApiResponse<ComprobanteCierreCheque>.Ok(comprobante, "Solicitud completada correctamente."));
    }

    [HttpGet("reportes/filtros")]
    [Authorize(Policy = VerReportes)]
    public async Task<ActionResult> FiltrosReportes(CancellationToken ct) =>
        Ok(ApiResponse<FiltrosReportesCheque>.Ok(await cheques.FiltrosReportesAsync(ct), "Filtros de reportes consultados correctamente."));
}
