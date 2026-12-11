using Finanzas.Application.Catalogos;

namespace Finanzas.Application.Auditoria;

public static class AuditoriaFinancieraOrigen
{
    public const string CuentasContables = "CUENTAS_CONTABLES";
    public const string OperacionesFinanzas = "OPERACIONES_FINANZAS";
}

public sealed record AuditoriaFinancieraQuery(
    int Page,
    int PageSize,
    string Origen,
    DateTime? FechaDesde,
    DateTime? FechaHasta,
    string? Modulo,
    string? Entidad,
    string? Accion,
    int? UsuarioAccion,
    string? IdRegistro,
    string? Search);

public sealed record AuditoriaFinancieraListItemResponse(
    long IdAuditoriaFinanciera,
    string Origen,
    string Modulo,
    string Entidad,
    string IdRegistro,
    string Accion,
    string? Descripcion,
    int? UsuarioAccion,
    string NombreUsuarioAccion,
    DateTime FechaAccion,
    bool TieneEstadoAnterior,
    bool TieneEstadoNuevo,
    bool TieneDetalle);

public sealed record AuditoriaFinancieraDetailResponse(
    long IdAuditoriaFinanciera,
    string Origen,
    string Modulo,
    string Entidad,
    string IdRegistro,
    string Accion,
    string? Descripcion,
    int? UsuarioAccion,
    string NombreUsuarioAccion,
    string? UsuarioNombreUsuarioAccion,
    DateTime FechaAccion,
    string? IpOrigen,
    string? CorrelationId,
    string? EstadoAnteriorJson,
    bool EstadoAnteriorEsJsonValido,
    string? EstadoNuevoJson,
    bool EstadoNuevoEsJsonValido,
    string? DetalleJson,
    bool DetalleEsJsonValido);

public sealed record AuditoriaFinancieraEntidadOptionResponse(string Modulo, string Entidad);

public sealed record AuditoriaFinancieraFilterOptionsResponse(
    IReadOnlyList<string> Modulos,
    IReadOnlyList<AuditoriaFinancieraEntidadOptionResponse> Entidades,
    IReadOnlyList<string> Acciones);

public interface IAuditoriaFinancieraService
{
    Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>> GetPageAsync(
        AuditoriaFinancieraQuery query, CancellationToken cancellationToken = default);

    Task<AuditoriaFinancieraDetailResponse?> GetDetailAsync(
        long idAuditoriaFinanciera, string origen, CancellationToken cancellationToken = default);

    Task<AuditoriaFinancieraFilterOptionsResponse> GetFilterOptionsAsync(
        string origen, CancellationToken cancellationToken = default);
}
