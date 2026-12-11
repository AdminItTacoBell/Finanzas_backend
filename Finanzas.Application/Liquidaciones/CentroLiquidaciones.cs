using Finanzas.Application.Catalogos;

namespace Finanzas.Application.Liquidaciones;

public sealed record LiquidacionOptionResponse(
    int IdTipoLiquidacion,
    string Codigo,
    string Nombre,
    bool RequiereCheque,
    bool RequiereReintegro);

public sealed record DescripcionLiquidacionOptionResponse(
    int IdDescripcionLiquidacion,
    int IdTipoLiquidacion,
    string Nombre);

public sealed record LiquidacionBootstrapResponse(
    IReadOnlyList<LiquidacionOptionResponse> TiposLiquidacion,
    IReadOnlyList<DescripcionLiquidacionOptionResponse> DescripcionesLiquidacion,
    IReadOnlyList<CatalogoOpcion> Ubicaciones,
    IReadOnlyList<CatalogoOpcion> Regiones,
    IReadOnlyList<CatalogoOpcion> Departamentos,
    IReadOnlyList<CatalogoOpcion> Usuarios,
    IReadOnlyList<CatalogoOpcion> Cheques,
    IReadOnlyList<CatalogoOpcion> CalendarioPeriodos,
    IReadOnlyList<CatalogoOpcion> CalendarioSemanas,
    IReadOnlyList<CatalogoOpcion> TiposDocumentoSat,
    IReadOnlyList<CatalogoOpcion> Bancos);

public sealed record LiquidacionDetalleResponse(
    int IdLiquidacionDetalle,
    int? IdDescripcionLiquidacion,
    string? DescripcionLiquidacion,
    int? IdCuentaContable,
    int? IdFacturaSat,
    int? IdDepartamento,
    DateTime FechaGasto,
    string Concepto,
    string? Descripcion,
    decimal Monto,
    decimal? MontoAprobado,
    string? EstadoDetalle,
    string? MotivoRechazo,
    string? NombreLiquidador,
    string? NumeroPlaca,
    decimal? Kilometraje);

public sealed record LiquidacionHistorialEstadoResponse(
    int IdLiquidacionHistorialEstado,
    string Estado,
    string? Comentario,
    int UsuarioAccion,
    string NombreUsuarioAccion,
    DateTime FechaAccion);

public sealed record LiquidacionResumenResponse(
    int IdLiquidacion,
    string NumeroLiquidacion,
    int IdTipoLiquidacion,
    string TipoLiquidacionCodigo,
    string TipoLiquidacionNombre,
    int? IdUbicacion,
    string? UbicacionNombre,
    int IdUsuarioSolicitante,
    string UsuarioSolicitanteNombre,
    int? IdUsuarioAprobador,
    string? UsuarioAprobadorNombre,
    DateTime FechaLiquidacion,
    decimal MontoTotal,
    decimal? MontoAprobado,
    string EstadoActual,
    DateTime FechaCreado);

public sealed record LiquidacionExpedienteResponse(
    int IdLiquidacion,
    string NumeroLiquidacion,
    int IdTipoLiquidacion,
    string TipoLiquidacionCodigo,
    string TipoLiquidacionNombre,
    int? IdCalendarioPeriodo,
    int? IdCalendarioSemana,
    int? IdCheque,
    int? IdUbicacion,
    string? UbicacionNombre,
    int IdUsuarioSolicitante,
    string UsuarioSolicitanteNombre,
    int? IdUsuarioAprobador,
    string? UsuarioAprobadorNombre,
    DateTime FechaLiquidacion,
    decimal MontoTotal,
    decimal? MontoAprobado,
    string EstadoActual,
    string? Observaciones,
    DateTime? FechaEnvio,
    DateTime? FechaAprobacion,
    DateTime? FechaCierre,
    IReadOnlyList<LiquidacionDetalleResponse> Detalles,
    IReadOnlyList<LiquidacionHistorialEstadoResponse> Historial);

public sealed record ConsultaLiquidaciones(int Page, int PageSize, int? IdTipoLiquidacion, int? IdUbicacion,
    string? EstadoActual, DateTime? FechaInicio, DateTime? FechaFin, string? SearchTerm);

public interface ICentroLiquidaciones
{
    Task<LiquidacionBootstrapResponse> ObtenerContextoAsync(CancellationToken ct);
    Task<CatalogoPagina<LiquidacionResumenResponse>> ListarAsync(ConsultaLiquidaciones consulta, CancellationToken ct);
    Task<LiquidacionExpedienteResponse?> ObtenerAsync(int id, CancellationToken ct);
}
