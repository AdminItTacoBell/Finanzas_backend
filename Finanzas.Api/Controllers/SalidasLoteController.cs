using System.Globalization;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Finanzas.Infrastructure.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/liquidaciones")]
public sealed class SalidasLoteController(ISalidasLote consultas, ContextoOperacion contexto,
    ErpInternalApiClient erp, ILogger<SalidasLoteController> logger) : ControllerBase
{
    internal const string PendientesCaja = "finanzas.liquidaciones.caja-chica-restaurante.salidas-lote";
    internal const string AmbosPermisosCaja = "VerSalidasLoteCajaChica";
    internal const string LotesGeneradosCaja = "finanzas.liquidaciones.caja-chica-restaurante.lotes-generados";
    internal const string SalidasOficina = "finanzas.liquidaciones.viaticos-oficina.salidas-lote";
    internal const string AprobarReposicionCaja = "AprobarReposicionCajaChica";

    [HttpGet("caja-chica-restaurante/mis-liquidaciones/borrador-gerente")]
    [Authorize(Policy = MisLiquidacionesController.Permiso)]
    public async Task<IActionResult> BorradorMiTienda([FromQuery] int idCalendarioSemana, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        if (!DateTime.TryParseExact(idCalendarioSemana.ToString(CultureInfo.InvariantCulture), "yyyyMMdd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
            return NotFound(ApiResponse<object>.Fail("No se encontraron liquidaciones para la fecha solicitada."));
        var datos = await consultas.PrepararBorradorCajaAsync(fecha, contexto.UsuarioId.Value, ct);
        if (datos is null)
            return NotFound(ApiResponse<object>.Fail("No se encontraron liquidaciones para la fecha solicitada."));
        var archivo = ExportacionesSalidasLote.BorradorCaja(datos, fecha);
        return File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
    }

    [HttpPost("viaticos-oficina/salidas-lote")]
    [HttpPost("viaticos-oficina/desembolsos-lote")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> GenerarOficina(GenerarSalidaLote solicitud, CancellationToken ct) =>
        GenerarAsync(TipoSalidaLote.ViaticosOficina, solicitud, ct);

    [HttpPost("caja-chica-restaurante/salidas-lote")]
    [Authorize(Policy = PendientesCaja)]
    public Task<IActionResult> GenerarCaja(GenerarSalidaLote solicitud, CancellationToken ct) =>
        GenerarAsync(TipoSalidaLote.CajaChica, solicitud, ct);

    [HttpPost("caja-chica-restaurante/salidas-lote/{id:int}/aprobar")]
    [Authorize(Policy = AprobarReposicionCaja)]
    public async Task<IActionResult> AprobarCaja(int id, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        try
        {
            var lote = await consultas.AprobarCajaAsync(id, contexto, ct);
            if (lote is null)
                return LoteNoEncontrado();
            if (lote.Fondos.Count > 0)
                await PublicarReposicionCajaAsync(lote, ct);
            return Ok(ApiResponse<DetalleSalidaLote>.Ok(lote.Detalle, "Lote aprobado. Saldo de cheques actualizado."));
        }
        catch (SalidaLoteInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }
    }

    private async Task<IActionResult> GenerarAsync(TipoSalidaLote tipo, GenerarSalidaLote solicitud, CancellationToken ct)
    {
        if (contexto.UsuarioId is not > 0)
            return Forbid();
        SalidaLoteGenerada lote;
        try
        {
            lote = await consultas.GenerarAsync(tipo, solicitud, contexto, ct);
        }
        catch (SalidaLoteInvalidaException ex) { return BadRequest(ApiResponse<object>.Fail(ex.Message)); }

        if (tipo == TipoSalidaLote.CajaChica)
        {
            await PublicarReposicionCajaAsync(lote, ct);
            return Ok(ApiResponse<DetalleSalidaLote>.Ok(lote.Detalle, "Reposición aplicada. Saldo de Caja Chica actualizado."));
        }

        await PublicarLoteAsync("api/internal/finanzas/alertas/lote-viaticos-oficina", lote.Detalle.IdLiquidacionSalidaLote,
            new { lote.Detalle.NumeroLote, Beneficiarios = lote.Beneficiarios.Select(x => new { x.IdUsuario, x.Monto }) }, ct);
        return Ok(ApiResponse<DetalleSalidaLote>.Ok(lote.Detalle, "Salida por lote generada correctamente."));
    }

    private Task PublicarReposicionCajaAsync(SalidaLoteGenerada lote, CancellationToken ct) =>
        PublicarLoteAsync("api/internal/finanzas/alertas/lote-caja-chica", lote.Detalle.IdLiquidacionSalidaLote,
            new { lote.Detalle.NumeroLote, lote.Beneficiarios, lote.Fondos }, ct);

    private async Task PublicarLoteAsync(string ruta, int idLote, object evento, CancellationToken ct)
    {
        try
        {
            var aviso = await erp.NotificarAsync<object>(ruta, evento, ct);
            if (aviso is null)
                logger.LogWarning("El lote {IdLote} se guardó y el ERP no confirmó el aviso.", idLote);
        }
        catch (ExternalServiceUnavailableException)
        {
            logger.LogWarning("El lote {IdLote} se guardó y el ERP no está disponible para el aviso.", idLote);
        }
    }

    [HttpGet("caja-chica-restaurante/salidas-lote/pendientes")]
    [Authorize(Policy = PendientesCaja)]
    public Task<IActionResult> CajaPendientes([FromQuery] ConsultaSalidasLote consulta, CancellationToken ct) =>
        PendientesAsync(TipoSalidaLote.CajaChica, consulta, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaLotes([FromQuery] ConsultaSalidasLote consulta, CancellationToken ct) =>
        ListarAsync(TipoSalidaLote.CajaChica, consulta, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaDetalle(int id, CancellationToken ct) => DetalleAsync(TipoSalidaLote.CajaChica, id, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}/exportar-constancia")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaConstancia(int id, CancellationToken ct) => ConstanciaAsync(TipoSalidaLote.CajaChica, id, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}/exportar-gp")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaGp(int id, CancellationToken ct) => ExportarCajaAsync(id, ExportacionesSalidasLote.CargaCaja, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}/exportar-gerentes")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaGerentes(int id, CancellationToken ct) => ExportarCajaAsync(id, ExportacionesSalidasLote.BorradorCaja, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}/exportar-banco")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaBanco(int id, CancellationToken ct) => ExportarCajaAsync(id, ExportacionesSalidasLote.BancoCaja, ct);

    [HttpGet("caja-chica-restaurante/salidas-lote/{id:int}/exportar-banco-area")]
    [Authorize(Policy = AmbosPermisosCaja)]
    public Task<IActionResult> CajaBancoArea(int id, CancellationToken ct) => ExportarCajaAsync(id, ExportacionesSalidasLote.BancoAreaCaja, ct);

    private async Task<IActionResult> ExportarCajaAsync(int id, Func<ExportacionLoteCaja, ArchivoSalidaLote> exportar, CancellationToken ct)
    {
        var lote = await consultas.PrepararExportacionCajaAsync(id, ct);
        if (lote is null)
            return LoteNoEncontrado();
        var archivo = exportar(lote);
        return File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
    }

    [HttpGet("viaticos-oficina/salidas-lote/pendientes")]
    [HttpGet("viaticos-oficina/desembolsos-lote/pendientes")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaPendientes([FromQuery] ConsultaSalidasLote consulta, CancellationToken ct) =>
        PendientesAsync(TipoSalidaLote.ViaticosOficina, consulta, ct);

    [HttpGet("viaticos-oficina/salidas-lote")]
    [HttpGet("viaticos-oficina/desembolsos-lote")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaLotes([FromQuery] ConsultaSalidasLote consulta, CancellationToken ct) =>
        ListarAsync(TipoSalidaLote.ViaticosOficina, consulta, ct);

    [HttpGet("viaticos-oficina/salidas-lote/{id:int}")]
    [HttpGet("viaticos-oficina/desembolsos-lote/{id:int}")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaDetalle(int id, CancellationToken ct) => DetalleAsync(TipoSalidaLote.ViaticosOficina, id, ct);

    [HttpGet("viaticos-oficina/salidas-lote/{id:int}/exportar-constancia")]
    [HttpGet("viaticos-oficina/desembolsos-lote/{id:int}/exportar-constancia")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaConstancia(int id, CancellationToken ct) => ConstanciaAsync(TipoSalidaLote.ViaticosOficina, id, ct);

    [HttpGet("viaticos-oficina/salidas-lote/{id:int}/exportar-carga")]
    [HttpGet("viaticos-oficina/desembolsos-lote/{id:int}/exportar-carga")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaCarga(int id, CancellationToken ct) =>
        ExportarOficinaAsync(id, ExportacionesSalidasLote.CargaOficina, ct);

    [HttpGet("viaticos-oficina/salidas-lote/{id:int}/exportar-pago")]
    [HttpGet("viaticos-oficina/desembolsos-lote/{id:int}/exportar-pago")]
    [Authorize(Policy = SalidasOficina)]
    public Task<IActionResult> OficinaPago(int id, CancellationToken ct) =>
        ExportarOficinaAsync(id, ExportacionesSalidasLote.PagoOficina, ct);

    private async Task<IActionResult> ExportarOficinaAsync(int id,
        Func<ExportacionLoteOficina, ArchivoSalidaLote> exportar, CancellationToken ct)
    {
        var lote = await consultas.PrepararExportacionOficinaAsync(id, ct);
        if (lote is null)
            return LoteNoEncontrado();
        var archivo = exportar(lote);
        return File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
    }

    private async Task<IActionResult> ListarAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct) =>
        Ok(ApiResponse<CatalogoPagina<SalidaLoteResumen>>.Ok(await consultas.ListarAsync(tipo, consulta, ct)));

    private async Task<IActionResult> PendientesAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct) =>
        Ok(ApiResponse<CatalogoPagina<SalidaLotePendiente>>.Ok(await consultas.PendientesAsync(tipo, consulta, ct)));

    private async Task<IActionResult> DetalleAsync(TipoSalidaLote tipo, int id, CancellationToken ct)
    {
        var lote = await consultas.DetalleAsync(tipo, id, ct);
        return lote is null ? LoteNoEncontrado() : Ok(ApiResponse<DetalleSalidaLote>.Ok(lote));
    }

    private async Task<IActionResult> ConstanciaAsync(TipoSalidaLote tipo, int id, CancellationToken ct)
    {
        var lote = await consultas.DetalleAsync(tipo, id, ct);
        if (lote is null)
            return LoteNoEncontrado();
        var archivo = tipo == TipoSalidaLote.CajaChica ? ExportacionesSalidasLote.ConstanciaCaja(lote)
            : ExportacionesSalidasLote.ConstanciaOficina(lote);
        return File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
    }

    private NotFoundObjectResult LoteNoEncontrado() => NotFound(ApiResponse<object>.Fail("Lote no encontrado."));
}
