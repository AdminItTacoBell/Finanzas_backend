using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record CapturaFacturaBodega(int IdFacturaSat, int IdDescripcionLiquidacion, string NombreQuienLiquida,
    int IdDepartamento, string? Observaciones, string? NumeroPlaca, decimal? Kilometraje, int? NumeroParcial = null);

public sealed record CapturaReciboBodega(int IdTipoDocumentoNoFiscal, DateOnly FechaEmision, decimal MontoTotal,
    string? DpiProveedor, string? NoDeposito, int IdDescripcionLiquidacion, string NombreQuienLiquida,
    int IdDepartamento, string? Observaciones, string? NumeroPlaca, decimal? Kilometraje, int? NumeroParcial = null);

public sealed record ViaticoBodegaRegistrado(int IdLiquidacion, string NumeroLiquidacion, int IdCheque,
    decimal SaldoChequeActual, string EstadoActual, DateTime FechaRegistro, int NumeroParcial);

public interface ICapturaViaticosBodega
{
    Task<IReadOnlyList<ChequeListadoBodega>> ChequesConViaticosAsync(CancellationToken ct);
    Task<ContextoCapturaBodega> ContextoCapturaBodegaAsync(int usuario, int? pais, CancellationToken ct);
    Task<ViaticoBodegaRegistrado> RegistrarFacturaAsync(CapturaFacturaBodega solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<ViaticoBodegaRegistrado> RegistrarReciboAsync(CapturaReciboBodega solicitud, ContextoOperacion contexto, CancellationToken ct);
}

public sealed record ChequeListadoBodega(int IdCheque, string NumeroCheque, string? NombreBanco, string EstadoCheque);

public sealed record ContextoCapturaBodega(int IdTipoLiquidacion, string TipoLiquidacionCodigo, string TipoLiquidacionNombre,
    IReadOnlyList<OpcionCheque<int>> TiposDocumentoNoFiscal, IReadOnlyList<DescripcionLiquidacionOptionResponse> DescripcionesLiquidacion,
    IReadOnlyList<OpcionCheque<int>> Usuarios, IReadOnlyList<RegionCapturaBodega> Regiones, IReadOnlyList<DepartamentoCapturaBodega> Departamentos,
    IReadOnlyList<ChequeCapturaBodega> ChequesActivos, ChequeCapturaBodega? ChequeActivoUsuario, bool TieneChequePendienteCierre,
    string? MensajePendiente);

public sealed record RegionCapturaBodega(int IdRegion, string Nombre);
public sealed record DepartamentoCapturaBodega(int IdDepartamento, int? IdRegion, string Nombre);
public sealed record ChequeCapturaBodega(int IdCheque, int IdUsuarioAsignado, int? IdBanco, int? IdUbicacion, string NumeroCheque,
    decimal MontoCheque, decimal SaldoActual, DateTime FechaAsignacion, DateTime? FechaVencimiento, DateTime? FechaLimiteRegistro,
    string? NombreBanco, string? NombreUbicacion, string EstadoCheque);
