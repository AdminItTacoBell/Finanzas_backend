using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record OpcionCheque<T>(T Value, string Label);
public sealed record TipoCheque(int IdTipoLiquidacion, string Codigo);
public sealed record UbicacionCheque(int IdUbicacion, int IdTipoUbicacion);

public sealed record ContextoCheques(
    IReadOnlyList<OpcionCheque<int>> Usuarios,
    IReadOnlyList<OpcionCheque<int>> Bancos,
    IReadOnlyList<OpcionCheque<int>> Ubicaciones,
    IReadOnlyList<OpcionCheque<int>> TiposLiquidacion,
    IReadOnlyList<TipoCheque> TiposCodigo,
    IReadOnlyList<UbicacionCheque> UbicacionesTipos);

public sealed record ConsultaCheques(int Page, int PageSize, string? SearchTerm, string? EstadoCheque,
    int? IdTipoLiquidacion, int IdPais);

public sealed record ChequeListado(
    int IdCheque, int IdTipoLiquidacion, string NombreTipoLiquidacion, int IdUsuarioAsignado, string NombreUsuarioAsignado,
    int? IdBanco, string? NombreBanco, int? IdUbicacion, string? NombreUbicacion, string NumeroCheque, decimal MontoCheque,
    decimal SaldoActual, decimal? MontoSobrante, DateTime FechaAsignacion, DateTime? FechaVencimiento,
    DateTime? FechaLimiteRegistro, string EstadoCheque, DateTime FechaCreado)
{
    public bool EsReintegro { get; init; }
}

public sealed record ConsultaCierresCheque(int Page, int PageSize, string? SearchTerm, string? EstadoCierre, int IdPais);

public sealed record ConsultaReportesCheque(int Page, int PageSize, string? SearchTerm, string? EstadoCierre,
    DateTime? FechaFacturaInicio, DateTime? FechaFacturaFin, string? NombreLiquidador, int? IdDepartamento);

public sealed record ConsultaReportesParciales(int Page = 1, int PageSize = 10, string? SearchTerm = null,
    string? EstadoRevision = null, DateTime? FechaFacturaInicio = null, DateTime? FechaFacturaFin = null,
    string? NombreLiquidador = null, int? IdDepartamento = null);

public sealed record ReporteParcialBodega(int IdCheque, string NumeroCheque, int NumeroParcial, string? CodigoBanco,
    string? NombreBanco, string NombreOperador, string? NombreUbicacion, int CantidadFacturas, decimal MontoRegistrado,
    decimal AprobadoFinanzas, int PendientesRevision, bool CapturaFinalizada, DateTime FechaUltimoRegistro, bool PuedeExportar);

public sealed record CierreChequeListado(
    int IdCierreCheque, int IdCheque, string NumeroCheque, string NombreUsuarioAsignado, string? NombreBanco, string? CodigoBanco,
    string? NombreUbicacion, decimal MontoCheque, decimal MontoGastado, decimal MontoSobrante, decimal MontoDepositado,
    string? FotoComprobante, DateTime? FechaDeposito, DateTime FechaCierre, DateTime? FechaEnvio, string? Observaciones,
    string? MotivoRechazo, string? ComentarioValidacion, DateTime? FechaValidacion, string EstadoCierre, string EstadoCheque);

public sealed record FiltrosReportesCheque(IReadOnlyList<OpcionCheque<string>> Liquidadores,
    IReadOnlyList<OpcionCheque<int>> Departamentos);

public sealed record ComprobanteCierreCheque(string Url, DateTimeOffset ExpiresAt);

public sealed record ChequeAsignadoBodega(int IdCheque, string NumeroCheque, decimal MontoCheque, decimal SaldoActual,
    DateTime FechaAsignacion, DateTime? FechaVencimiento, DateTime? FechaLimiteRegistro, string? NombreBanco,
    string? NombreUbicacion, string EstadoCheque, int? IdCierreCheque, string? EstadoCierre, string? FotoComprobante,
    DateTime? FechaDeposito, DateTime? FechaEnvio, string? Observaciones, string? MotivoRechazo, string? ComentarioValidacion,
    int TotalLiquidaciones, int LiquidacionesPendientesGerente, int LiquidacionesPendientesFinanzas)
{
    public decimal MontoGastado => Math.Round(MontoCheque - SaldoActual, 2);
}
public sealed record ExtensionPlazoCheque(DateTime FechaLimiteRegistro, string Motivo);
public sealed record ResolverCierreCheque(string? Comentario);
public sealed record ComprobanteCierreEntrada(string NombreArchivo, byte[] Contenido);
public sealed record EnviarCierreCheque(int IdCheque, decimal MontoDepositado, DateTime? FechaDeposito,
    string? Observaciones, ComprobanteCierreEntrada? Comprobante);
public sealed record CierreChequeEnviado(int IdCierreCheque, int IdCheque, decimal MontoGastado, decimal MontoSobrante,
    decimal MontoDepositado, string? FotoComprobante, DateTime? FechaDeposito, DateTime FechaCierre, DateTime? FechaEnvio,
    string? MotivoRechazo, string? ComentarioValidacion, DateTime? FechaValidacion, string EstadoCierre);
public sealed record CorreccionPeriodoCheque(DateTime FechaAsignacion, DateTime FechaVencimiento, string Motivo);
public sealed record EdicionCheque(int IdTipoLiquidacion, int IdUsuarioAsignado, int? IdBanco, int? IdUbicacion, string NumeroCheque,
    decimal MontoCheque, DateTime FechaAsignacion, DateTime? FechaVencimiento, string EstadoCheque, int? IdPais = null, bool? EsReintegro = null);

public interface IConsultasCheques
{
    Task<ContextoCheques> ContextoAsync(int idUsuario, int? idPais, CancellationToken ct);
    Task<CatalogoPagina<ChequeListado>> ListarAsync(ConsultaCheques consulta, CancellationToken ct);
    Task<CatalogoPagina<CierreChequeListado>> CierresAsync(ConsultaCierresCheque consulta, CancellationToken ct);
    Task<CatalogoPagina<CierreChequeListado>> ReportesAsync(ConsultaReportesCheque consulta, CancellationToken ct);
    Task<FiltrosReportesCheque> FiltrosReportesAsync(CancellationToken ct);
    Task<CatalogoPagina<ReporteParcialBodega>> ReportesParcialesAsync(ConsultaReportesParciales consulta, int usuario,
        bool consultaGlobal, bool exportacionGlobal, bool operador, CancellationToken ct);
    Task<ComprobanteCierreCheque?> ComprobanteAsync(int idCierreCheque, CancellationToken ct);
    Task<IReadOnlyList<ChequeAsignadoBodega>> ChequesAsignadosBodegaAsync(int idUsuario, bool soloCierresPendientes, CancellationToken ct);
    Task<ComprobanteCierreCheque?> ComprobanteBodegaAsync(int idCheque, int idUsuario, CancellationToken ct);
}

public interface IEscriturasCheques
{
    Task<ChequeListado?> CrearAsync(EdicionCheque solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<CierreChequeListado?> ResolverCierreAsync(int idCierre, bool validar, ResolverCierreCheque solicitud,
        ContextoOperacion contexto, CancellationToken ct);
    Task<CierreChequeEnviado> EnviarCierreAsync(EnviarCierreCheque solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<ChequeListado?> EditarAsync(int idCheque, EdicionCheque solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<ChequeListado?> ExtenderPlazoAsync(int idCheque, ExtensionPlazoCheque solicitud, ContextoOperacion contexto, CancellationToken ct);
    Task<ChequeListado?> CorregirPeriodoAsync(int idCheque, CorreccionPeriodoCheque solicitud, ContextoOperacion contexto, CancellationToken ct);
}

public sealed class EscrituraChequeInvalidaException(string mensaje) : Exception(mensaje);
