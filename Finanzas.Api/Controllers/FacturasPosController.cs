using System.Globalization;
using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/facturas")]
public sealed class FacturasPosController(
    IFacturasPos facturas,
    ErpRestaurantesAutorizados alcance,
    ErpInternalApiClient administracion) : ControllerBase
{
    internal const string PermisoVer = "finanzas.facturas.ver";
    internal const string PermisoDetalle = "finanzas.facturas.detalle";
    internal const string PermisoPagos = "finanzas.facturas.pagos";

    [HttpGet]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<PaginaFacturasPos>>> Catalogo(
        [FromQuery] FiltrosFacturasPos filtros, CancellationToken ct)
    {
        var desde = filtros.FechaDesde is { } fechaDesde ? DateOnly.FromDateTime(fechaDesde) : (DateOnly?)null;
        var hasta = filtros.FechaHasta is { } fechaHasta ? DateOnly.FromDateTime(fechaHasta) : (DateOnly?)null;
        var page = Math.Max(filtros.Page, 1);
        var pageSize = filtros.PageSize < 1 ? 10 : Math.Min(filtros.PageSize, 100);
        var fechaMinimaSql = new DateOnly(1753, 1, 1);
        if (desde > hasta)
            return BadRequest(ApiResponse<PaginaFacturasPos>.Fail("La fecha inicial no puede ser posterior a la fecha final."));
        if (desde < fechaMinimaSql || hasta < fechaMinimaSql || hasta == DateOnly.MaxValue)
            return BadRequest(ApiResponse<PaginaFacturasPos>.Fail("Selecciona un rango de fechas válido para consultar facturas."));
        if ((long)(page - 1) * pageSize > int.MaxValue)
            return BadRequest(ApiResponse<PaginaFacturasPos>.Fail("La página solicitada supera el límite."));

        var permitidas = await TiendasAsync(filtros.IdPais, ct);
        var tiendas = (filtros.IdsRestaurante.Length == 0 ? permitidas : permitidas.Intersect(filtros.IdsRestaurante))
            .Except(filtros.IdsRestauranteExcluidos).ToArray();
        var vacia = new PaginaFacturasPos([], page, pageSize, 0, 1);
        if (tiendas.Length == 0 || filtros.SinPuntosVenta || filtros.SinTiposPago)
            return Ok(ApiResponse<PaginaFacturasPos>.Ok(vacia));

        var puntos = IdsPositivos(filtros.IdsPuntoVenta);
        var puntosExcluidos = IdsPositivos(filtros.IdsPuntoVentaExcluidos);
        if (puntosExcluidos.Length > 0)
        {
            var referencias = await administracion.GetAsync<PuntosVentaRespuesta>(
                "api/internal/finanzas/voucher", ct);
            if (referencias?.PuntosVenta is not { } puntosVenta || puntosVenta.Any(punto => punto.IdRestaurante <= 0))
                throw new ExternalServiceUnavailableException("Administración no devolvió los puntos de venta por restaurante.");

            var disponibles = puntosVenta.Where(punto => tiendas.Contains(punto.IdRestaurante))
                .Select(punto => punto.IdPuntoVenta);
            puntos = AplicarExclusiones(disponibles, puntos, puntosExcluidos);
            if (puntos.Length == 0)
                return Ok(ApiResponse<PaginaFacturasPos>.Ok(vacia));
        }

        var tiposPago = IdsPositivos(filtros.IdsTipoPago);
        var tiposExcluidos = IdsPositivos(filtros.IdsTipoPagoExcluidos);
        if (tiposExcluidos.Length > 0)
        {
            var activos = await TiposPagoActivosAsync(ct);
            tiposPago = AplicarExclusiones(activos.Select(tipo => tipo.IdTipoPago), tiposPago, tiposExcluidos);
            if (tiposPago.Length == 0)
                return Ok(ApiResponse<PaginaFacturasPos>.Ok(vacia));
        }

        var texto = string.IsNullOrWhiteSpace(filtros.SearchTerm) ? null : filtros.SearchTerm.Trim();
        long? numero = long.TryParse(texto, out var noFactura) ? noFactura : null;
        decimal? monto = decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var valor) ||
            decimal.TryParse(texto, NumberStyles.Number, CultureInfo.CurrentCulture, out valor) ? valor : null;
        var consulta = new ConsultaFacturasPos(page, pageSize, desde, hasta, tiendas, puntos, texto, numero, monto, tiposPago);
        return Ok(ApiResponse<PaginaFacturasPos>.Ok(await facturas.ObtenerPaginaAsync(consulta, ct)));
    }

    [HttpGet("tipos-pago")]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaTipoPagoOption>>>> TiposPago(CancellationToken ct)
    {
        var tipos = await TiposPagoActivosAsync(ct);
        IReadOnlyList<FacturaTipoPagoOption> opciones = tipos.OrderBy(tipo => tipo.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(tipo => new FacturaTipoPagoOption(tipo.IdTipoPago, tipo.Nombre)).ToArray();
        return Ok(ApiResponse<IReadOnlyList<FacturaTipoPagoOption>>.Ok(opciones));
    }

    [HttpGet("{idFactura:long}")]
    [Authorize(Policy = PermisoVer)]
    public async Task<ActionResult<ApiResponse<FacturaResponse>>> Encabezado(long idFactura, int? idPais, CancellationToken ct)
    {
        var consulta = await ConsultaAsync(idFactura, idPais, ct);
        var encabezado = consulta is null ? null : await facturas.ObtenerEncabezadoAsync(consulta, ct);
        return encabezado is null ? FacturaNoEncontrada<FacturaResponse>() : Ok(ApiResponse<FacturaResponse>.Ok(encabezado));
    }

    [HttpGet("{idFactura:long}/detalle")]
    [Authorize(Policy = PermisoDetalle)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaDetalleResponse>>>> Detalle(long idFactura, int? idPais, CancellationToken ct)
    {
        var consulta = await ConsultaAsync(idFactura, idPais, ct);
        if (consulta is null || await facturas.ObtenerEncabezadoAsync(consulta, ct) is null)
            return FacturaNoEncontrada<IReadOnlyList<FacturaDetalleResponse>>();

        return Ok(ApiResponse<IReadOnlyList<FacturaDetalleResponse>>.Ok(await facturas.ObtenerDetalleAsync(consulta, ct)));
    }

    [HttpGet("{idFactura:long}/pagos")]
    [Authorize(Policy = PermisoPagos)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<FacturaPagoResponse>>>> Pagos(long idFactura, int? idPais, CancellationToken ct)
    {
        var consulta = await ConsultaAsync(idFactura, idPais, ct);
        if (consulta is null || await facturas.ObtenerEncabezadoAsync(consulta, ct) is null)
            return FacturaNoEncontrada<IReadOnlyList<FacturaPagoResponse>>();

        return Ok(ApiResponse<IReadOnlyList<FacturaPagoResponse>>.Ok(await facturas.ObtenerPagosAsync(consulta, ct)));
    }

    private Task<int[]> TiendasAsync(int? idPais, CancellationToken ct) =>
        alcance.ObtenerAsync(idPais, Request.Headers.Authorization.ToString(), ct);

    private async Task<ConsultaFacturaPos?> ConsultaAsync(long idFactura, int? idPais, CancellationToken ct)
    {
        if (idFactura <= 0)
            return null;

        var tiendas = await TiendasAsync(idPais, ct);
        return tiendas.Length == 0 ? null : new ConsultaFacturaPos(idFactura, tiendas);
    }

    private async Task<TipoPagoReferencia[]> TiposPagoActivosAsync(CancellationToken ct)
    {
        var referencias = await administracion.GetAsync<TiposPagoRespuesta>(
            "api/internal/finanzas/ventas-efectivo", ct);
        var tipos = referencias?.TiposPago
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió los tipos de pago.");
        return tipos.Where(tipo => tipo.Estado == 1).ToArray();
    }

    private NotFoundObjectResult FacturaNoEncontrada<T>() =>
        NotFound(ApiResponse<T>.Fail("La factura no existe."));

    private static int[] IdsPositivos(int[] ids) => ids.Where(id => id > 0).Distinct().ToArray();

    private static int[] AplicarExclusiones(IEnumerable<int> disponibles, int[] incluidos, int[] excluidos) =>
        (incluidos.Length == 0 ? disponibles : disponibles.Intersect(incluidos)).Except(excluidos).ToArray();

    private sealed record PuntosVentaRespuesta(PuntoVentaReferencia[]? PuntosVenta);
    private sealed record PuntoVentaReferencia(int IdPuntoVenta, int IdRestaurante);
    private sealed record TiposPagoRespuesta(TipoPagoReferencia[]? TiposPago);
    private sealed record TipoPagoReferencia(int IdTipoPago, string Nombre, int Estado);
}

public sealed class FiltrosFacturasPos
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public int? IdPais { get; set; }
    public string? SearchTerm { get; set; }
    public bool SinPuntosVenta { get; set; }
    public bool SinTiposPago { get; set; }
    [FromQuery(Name = "idRestaurante")] public int[] IdsRestaurante { get; set; } = [];
    [FromQuery(Name = "idRestauranteExcluido")] public int[] IdsRestauranteExcluidos { get; set; } = [];
    [FromQuery(Name = "idPuntoVenta")] public int[] IdsPuntoVenta { get; set; } = [];
    [FromQuery(Name = "idPuntoVentaExcluido")] public int[] IdsPuntoVentaExcluidos { get; set; } = [];
    [FromQuery(Name = "idTipoPago")] public int[] IdsTipoPago { get; set; } = [];
    [FromQuery(Name = "idTipoPagoExcluido")] public int[] IdsTipoPagoExcluidos { get; set; } = [];
}

public sealed record FacturaTipoPagoOption(int IdTipoPago, string Nombre);
