using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record CapturaFacturasCaja(int IdUbicacion, IReadOnlyList<FacturaCapturaCaja> Facturas);
public sealed record FacturaCapturaCaja(int IdFacturaSat, int? IdCuentaContable, string Concepto);
public sealed record CapturaRecibosCaja(int IdUbicacion, IReadOnlyList<ReciboCapturaCaja> Recibos);
public sealed record ReciboCapturaCaja(int IdTipoDocumentoNoFiscal, DateOnly FechaEmision, decimal MontoTotal, string? DpiProveedor,
    string? NoDeposito, string? ConceptoDocumento, int? IdCuentaContable);

public sealed record CajaChicaRegistrada(int IdLiquidacion, string NumeroLiquidacion, int IdCheque, string NumeroCheque,
    decimal SaldoChequeActual, string EstadoActual, int TotalFacturas, decimal MontoTotal, DateTime FechaRegistro);

public sealed record ContextoCapturaCaja(int IdTipoLiquidacion, string TipoLiquidacionCodigo, string TipoLiquidacionNombre,
    IReadOnlyList<OpcionCheque<int>> TiposDocumentoNoFiscal, IReadOnlyList<OpcionCheque<int>> UbicacionesRestaurante,
    IReadOnlyList<object> SemanasCalendario, IReadOnlyList<ChequeCapturaCaja> ChequesActivos, IReadOnlyList<CuentaCapturaCaja> CuentasContables);
public sealed record ChequeCapturaCaja(int IdCheque, int? IdUbicacion, string NumeroCheque, decimal MontoCheque, decimal SaldoActual,
    DateTime FechaAsignacion, DateTime? FechaVencimiento, string? NombreBanco, string NombreUbicacion, string EstadoCheque);
public sealed record CuentaCapturaCaja(int IdCuentaContable, int IdUbicacion, string NumeroCuenta, string DescripcionCuenta, string Label);

public interface ICapturaCajaChica
{
    Task<ContextoCapturaCaja> ContextoCapturaCajaAsync(int usuario, int? pais, bool revisor, CancellationToken ct);
    Task<CajaChicaRegistrada> RegistrarFacturaCajaAsync(CapturaFacturasCaja solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<CajaChicaRegistrada> RegistrarReciboCajaAsync(CapturaRecibosCaja solicitud, ContextoOperacion contexto, CancellationToken ct);
}
