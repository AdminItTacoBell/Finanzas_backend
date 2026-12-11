using Finanzas.Application.Catalogos;

namespace Finanzas.Application.Liquidaciones;

public sealed record CajaChicaExpediente(
    int IdLiquidacion, string NumeroLiquidacion, int? IdCheque, string? NumeroCheque, int IdUbicacion,
    string NombreUbicacion, int IdCalendarioSemana, string SemanaLabel, DateTime FechaCierreFiscal,
    int IdUsuarioSolicitante, string NombreSolicitante, string? NombreAprobador, decimal MontoTotal, decimal? MontoAprobado,
    string EstadoActual, string? Observaciones, DateTime FechaCreado, DateTime? FechaEnvio, DateTime? FechaAprobacion,
    IReadOnlyList<DetalleExpedienteLiquidacion> Detalles, IReadOnlyList<HistorialEstadoLiquidacion> Historial);

public sealed record DetalleExpedienteLiquidacion(
    int IdLiquidacionDetalle, int? IdCuentaContable, string? NumeroCuentaContable, string? DescripcionCuentaContable,
    int? IdFacturaSat, string? SerieFactura, string? NumeroFactura, string? NitEmisor, string? NombreEmisor,
    DateTime? FechaEmision, string? EstadoSat, string Concepto, string? Descripcion, decimal Monto, decimal? MontoAprobado,
    string? EstadoDetalle, string? MotivoRechazo, int? IdDocumentoNoFiscal, string? NumeroDocumento,
    string? TipoDocumentoNoFiscal, string? ConceptoDocumento);

public sealed record HistorialEstadoLiquidacion(
    int IdLiquidacionHistorialEstado, string Estado, string? Comentario, int UsuarioAccion,
    string NombreUsuarioAccion, DateTime FechaAccion);

public sealed record MisLiquidacionesConsulta(int Page, int PageSize, string? SearchTerm,
    DateTime? FechaInicio, DateTime? FechaFin, string? EstadoActual = null);

public sealed record CajaChicaSemana(int IdCalendarioSemana, string SemanaLabel, DateTime? FechaInicio, DateTime? FechaFin,
    int IdUbicacion, string NombreUbicacion, decimal MontoTotal, int CantidadLiquidaciones, int CantidadFacturas, string EstadoResumen);

public sealed record CajaChicaListado(int IdLiquidacion, string NumeroLiquidacion, int IdUbicacion, string NombreUbicacion,
    string NombreSolicitante, string? NombreAprobador, string SemanaLabel, int IdCalendarioSemana, int TotalFacturas,
    decimal MontoTotal, decimal? MontoAprobado, string EstadoActual, DateTime FechaCreado, DateTime? FechaEnvio);

public interface IMisLiquidaciones
{
    Task<CajaChicaExpediente?> ExpedienteAsync(int idLiquidacion, int? propietario, CancellationToken ct);
    Task<IReadOnlyList<CajaChicaExpediente>> ExpedientesAsync(IReadOnlyList<int> ids, CancellationToken ct);
    Task<CatalogoPagina<CajaChicaListado>> ListarAsync(int usuario, int? semana, MisLiquidacionesConsulta consulta, CancellationToken ct);
    Task<CatalogoPagina<CajaChicaSemana>> SemanasAsync(int usuario, MisLiquidacionesConsulta consulta, CancellationToken ct);
}
