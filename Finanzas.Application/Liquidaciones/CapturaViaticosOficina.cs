using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record FacturaCapturaOficina(int IdFacturaSat, int? IdDescripcionLiquidacion, string Concepto);
public sealed record ReciboCapturaOficina(int IdTipoDocumentoNoFiscal, DateOnly FechaEmision, decimal MontoTotal,
    string? DpiProveedor, string? NoDeposito, string? ConceptoDocumento, int? IdDescripcionLiquidacion);
public sealed record CapturaFacturasOficina(int IdUbicacion, IReadOnlyList<FacturaCapturaOficina> Facturas, string? Observaciones);
public sealed record CapturaRecibosOficina(int IdUbicacion, IReadOnlyList<ReciboCapturaOficina> Recibos, string? Observaciones);
public sealed record ExpedienteOficinaRegistrado(int IdLiquidacion, string NumeroLiquidacion, string EstadoActual,
    decimal MontoTotal, DateTime FechaRegistro);
public sealed record CapturaOficinaRegistrada(int TotalLiquidaciones, int TotalFacturas, decimal MontoTotal,
    DateTime FechaRegistro, IReadOnlyList<ExpedienteOficinaRegistrado> Liquidaciones);

public interface ICapturaViaticosOficina
{
    Task<CapturaOficinaRegistrada> RegistrarFacturasAsync(CapturaFacturasOficina solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<CapturaOficinaRegistrada> RegistrarRecibosAsync(CapturaRecibosOficina solicitud, ContextoOperacion contexto, CancellationToken ct);
}

public sealed class CapturaOficinaInvalidaException(string mensaje) : Exception(mensaje);
