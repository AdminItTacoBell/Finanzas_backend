using Finanzas.Application.Catalogos;

namespace Finanzas.Application.Liquidaciones;

public enum BandejaLiquidacion { Propias, Gerencia, Finanzas }

public sealed record FiltroLiquidacion(int Page = 1, int PageSize = 10, string? SearchTerm = null, string? EstadoActual = null,
    DateTime? FechaInicio = null, DateTime? FechaFin = null, int? IdUbicacion = null, string? NombreSolicitante = null);

public sealed record FiltroBodega(int Page = 1, int PageSize = 10, string? SearchTerm = null, int? IdCheque = null,
    DateTime? FechaFacturaInicio = null, DateTime? FechaFacturaFin = null, DateTime? FechaRegistroInicio = null, DateTime? FechaRegistroFin = null);

public sealed record ViaticoOficinaListado(int IdLiquidacion, Guid? IdGrupoEnvio, string NumeroLiquidacion, string NombreUbicacion,
    string NombreSolicitante, string SemanaLabel, int TotalFacturas, string TipoDocumento, decimal MontoTotal, decimal? MontoAprobado,
    string EstadoActual, DateTime FechaCreado, DateTime? FechaEnvio, string? Concepto, string? NombreEmisor);

public sealed record ViaticoBodegaListado(int IdLiquidacion, int IdLiquidacionDetalle, int? IdFacturaSat, string? Serie,
    string NumeroFactura, string? NitEmisor, string Proveedor, DateTime FechaFactura, DateTime FechaRegistro, string UsuarioLiquida,
    decimal Monto, string Region, string Departamento, string EstadoActual, string? Referencia, string? EstadoSat);

public sealed record ViaticoBodegaRevision(int IdLiquidacion, string NumeroLiquidacion, int IdUbicacion, string NombreUbicacion,
    string NombreSolicitante, string? NombreAprobador, decimal MontoTotal, decimal? MontoAprobado, string EstadoActual,
    DateTime FechaCreado, int? NumeroSemana);

public sealed record ViaticoOficinaExpediente(
    int IdLiquidacion, string NumeroLiquidacion, int IdUbicacion, string NombreUbicacion,
    int IdCalendarioSemana, string SemanaLabel, DateTime FechaCierreFiscal, int IdUsuarioSolicitante, string NombreSolicitante,
    decimal MontoTotal, decimal? MontoAprobado, string EstadoActual, string? Observaciones, DateTime FechaCreado,
    DateTime? FechaEnvio, DateTime? FechaAprobacion, IReadOnlyList<ViaticoOficinaDetalle> Detalles,
    IReadOnlyList<HistorialEstadoLiquidacion> Historial);

public sealed record ViaticoOficinaDetalle(
    int IdLiquidacionDetalle, int? IdFacturaSat, int? IdDescripcionLiquidacion, string? DescripcionLiquidacion,
    int? IdCuentaContable, string? NumeroCuentaContable, string? DescripcionCuentaContable,
    string? SerieFactura, string? NumeroFactura, string? NombreEmisor, string? NitEmisor, DateTime? FechaEmision,
    string? EstadoSat, string Concepto, string? Descripcion, decimal Monto, decimal? MontoAprobado, string? EstadoDetalle,
    string? MotivoRechazo, bool ExcedeLimiteAlimentacion, int? IdDocumentoNoFiscal, string? NumeroDocumento,
    string? TipoDocumentoNoFiscal, string? ConceptoDocumento);

public sealed record ViaticoBodegaExpediente(
    int IdLiquidacion, string NumeroLiquidacion, int? IdCheque, string? NumeroCheque, int? IdUbicacion, string NombreUbicacion,
    int IdUsuarioSolicitante, string NombreSolicitante, string? NombreAprobador, decimal MontoTotal, decimal? MontoAprobado,
    string EstadoActual, string? Observaciones, DateTime FechaCreado, DateTime? FechaAprobacion,
    IReadOnlyList<DetalleExpedienteLiquidacion> Detalles, IReadOnlyList<HistorialEstadoLiquidacion> Historial, int? NumeroParcial);

public sealed record ViaticoOficinaReintegro(
    int? IdLiquidacionReintegro, int IdLiquidacion, string NumeroLiquidacion, string NombreUbicacion, int IdUsuarioSolicitante,
    string NombreSolicitante, decimal MontoReintegro, int? IdUsuarioCuentaBancaria, string? NombreCuenta, string? NumeroCuenta,
    string? NombreBanco, string EstadoReintegro, string EstadoLiquidacion, DateTime FechaCreado, DateTime? FechaAprobacion,
    DateTime? FechaProgramadaPago, DateTime? FechaPago, string? ReferenciaPago, string? Observaciones);

public sealed record TipoGastoContextoOficina(int IdDescripcionLiquidacion, int IdTipoLiquidacion, string Nombre);
public sealed record ContextoCreacionOficina(int IdTipoLiquidacion, string TipoLiquidacionCodigo, string TipoLiquidacionNombre,
    IReadOnlyList<CatalogoOpcion> TiposDocumentoNoFiscal, IReadOnlyList<CatalogoOpcion> UbicacionesOperativas,
    IReadOnlyList<TipoGastoContextoOficina> TiposDeGasto)
{
    public IReadOnlyList<object> SemanasCalendario => [];
}

public interface IListadosLiquidaciones
{
    Task<ContextoCreacionOficina?> ContextoOficinaAsync(int? idPais, CancellationToken ct);
    Task<CatalogoPagina<CajaChicaListado>> CajaChicaAsync(BandejaLiquidacion bandeja, FiltroLiquidacion filtro, CancellationToken ct);
    Task<CatalogoPagina<ViaticoOficinaListado>> OficinaAsync(BandejaLiquidacion bandeja, int usuario, FiltroLiquidacion filtro, CancellationToken ct);
    Task<CatalogoPagina<ViaticoBodegaListado>> BodegaAsync(FiltroBodega filtro, CancellationToken ct);
    Task<CatalogoPagina<ViaticoBodegaRevision>> RevisarBodegaAsync(BandejaLiquidacion bandeja, FiltroLiquidacion filtro, CancellationToken ct);
    Task<ViaticoOficinaExpediente?> ExpedienteOficinaAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<ViaticoBodegaExpediente>> ExpedientesBodegaAsync(IReadOnlyList<int> ids, CancellationToken ct);
    Task<CatalogoPagina<ViaticoOficinaReintegro>> ReintegrosOficinaAsync(
        int page, int pageSize, string? searchTerm, string? estadoReintegro, CancellationToken ct);
}
