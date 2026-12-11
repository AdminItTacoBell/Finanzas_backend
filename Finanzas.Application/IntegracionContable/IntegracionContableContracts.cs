using Finanzas.Application.Catalogos;

namespace Finanzas.Application.IntegracionContable;

public sealed record IntegracionContableLoteLineaResponse(
    int IdIntegracionContableLoteLinea,
    int OrdenLinea,
    string NumeroCuenta,
    string? Descripcion,
    decimal MontoDebito,
    decimal MontoCredito);

public sealed record IntegracionContableLoteResponse(
    int IdIntegracionContableLote,
    string NumeroLote,
    string OrigenIntegracion,
    DateTime FechaTransaccion,
    string Referencia,
    string NombreArchivo,
    string? RutaArchivo,
    int TotalLineas,
    decimal TotalDebito,
    decimal TotalCredito,
    int EstadoIntegracion,
    string? CorrelationId,
    string? CodigoResultado,
    string? MensajeResultado,
    DateTime? FechaEnvio,
    DateTime? FechaRespuesta,
    int IntentosEnvios,
    int Estado);

public sealed record IntegracionContableLoteDetalleResponse(
    int IdIntegracionContableLote,
    string NumeroLote,
    string OrigenIntegracion,
    DateTime FechaTransaccion,
    string Referencia,
    string NombreArchivo,
    string? RutaArchivo,
    int TotalLineas,
    decimal TotalDebito,
    decimal TotalCredito,
    int EstadoIntegracion,
    string? CorrelationId,
    string? CodigoResultado,
    string? MensajeResultado,
    string? DetalleError,
    string? RequestSoap,
    string? ResponseSoap,
    DateTime? FechaEnvio,
    DateTime? FechaRespuesta,
    int IntentosEnvios,
    int Estado,
    IReadOnlyList<IntegracionContableLoteLineaResponse> Lineas);

public sealed record IntegracionContableLoteCreateRequest(
    string NumeroLote,
    string NombreArchivo,
    byte[] ArchivoContenido,
    string? OrigenIntegracion = null);

public sealed record IntegracionContableInhabilitarRequest(
    string Motivo,
    bool ConfirmacionGp = false);

public interface IIntegracionContableService
{
    Task<CatalogoPagina<IntegracionContableLoteResponse>> GetPageAsync(
        int page,
        int pageSize,
        DateTime? fechaInicio = null,
        DateTime? fechaFin = null,
        int? estadoIntegracion = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default);

    Task<IntegracionContableLoteDetalleResponse?> GetByIdAsync(
        int idIntegracionContableLote,
        CancellationToken cancellationToken = default);

    Task<IntegracionContableLoteDetalleResponse> CreateAsync(
        IntegracionContableLoteCreateRequest request,
        int? userId,
        CancellationToken cancellationToken = default);

    Task<IntegracionContableLoteDetalleResponse> ReenviarAsync(
        int idIntegracionContableLote,
        int? userId,
        CancellationToken cancellationToken = default);

    Task<IntegracionContableLoteDetalleResponse> ReemplazarExcelAsync(
        int idIntegracionContableLote,
        string nombreArchivo,
        byte[] archivoContenido,
        int? userId,
        CancellationToken cancellationToken = default);

    Task<IntegracionContableLoteDetalleResponse> InhabilitarAsync(
        int idIntegracionContableLote,
        IntegracionContableInhabilitarRequest request,
        int? userId,
        CancellationToken cancellationToken = default);
}
