using Finanzas.Application.Catalogos;

namespace Finanzas.Application.Conciliacion;

public sealed record AlcanceConciliacion(int IdPais, int[] Permitidos, int Page = 1, int PageSize = 20,
    string? Proveedor = null, int? Estado = null, DateTime? Desde = null, DateTime? Hasta = null, string? Buscar = null, bool Consolidado = false)
{
    public DateTime? PublicadosHastaUtc { get; init; }
}

public sealed record ConciliacionResponse(int Id, string Proveedor, string Moneda, string FechaInicio,
    string FechaFin, int NumeroRevision, DateTime FechaCreado, DateTime FechaCorte,
    int IdEstadoConciliacion, string Estado, string Usuario, int Archivos, string AlcanceTiendasJson, string? MensajeError);
public sealed record ConciliacionProgresoResponse(int Id, int IdEstadoConciliacion, string? EtapaProcesamiento,
    int FilasProcesadas, int IntentosProcesamiento, string? MensajeError, DateTime? FechaInicioProceso, DateTime? FechaFinProceso);
public sealed record ConciliacionArchivoResponse(int Id, string NombreArchivo, string Proveedor,
    long TamanoArchivoBytes, string FechaDocumento, string Estado, DateTime FechaCreado,
    int TotalTransacciones, int TotalAdvertencias, int TotalErrores);
public sealed record ConciliacionObservacionTienda(int IdRestaurante, string Tienda, string Observaciones,
    string? VersionRegistro, DateTime? FechaCreado, DateTime? FechaModificado);
public sealed record ConciliacionColumna(string Campo, string Etiqueta, string Tipo, bool Oculta = false);
public sealed record ConciliacionTablaResponse(IReadOnlyList<Dictionary<string, object?>> Items,
    int Page, int PageSize, int TotalCount, int TotalPages, IReadOnlyList<ConciliacionColumna> Columnas);
public sealed record ConciliacionDescarga(Stream Contenido, string NombreArchivo);

public interface IConciliacionConsultas
{
    Task<IReadOnlyList<EstadoCorteConciliacion>> EstadosDeCorteAsync(CancellationToken ct);
    Task<CatalogoPagina<ConciliacionResponse>> ListarAsync(AlcanceConciliacion alcance, CancellationToken ct);
    Task<ConciliacionResponse?> ObtenerAsync(int id, AlcanceConciliacion alcance, CancellationToken ct);
    Task<ConciliacionProgresoResponse?> ProgresoAsync(int id, AlcanceConciliacion alcance, CancellationToken ct);
    Task<IReadOnlyList<ConciliacionArchivoResponse>> ArchivosAsync(int id, AlcanceConciliacion alcance, CancellationToken ct);
    Task<IReadOnlyList<ConciliacionObservacionTienda>> ObservacionesAsync(int id, AlcanceConciliacion alcance, CancellationToken ct);
    Task<ConciliacionTablaResponse> VistaAsync(int id, string vista, int? idRestaurante, AlcanceConciliacion alcance, CancellationToken ct);
    Task<ConciliacionDescarga> ExportAsync(int id, int? idRestaurante, AlcanceConciliacion alcance,
        Finanzas.Application.Common.ContextoOperacion solicitud, CancellationToken ct);
}

public sealed record EstadoCorteConciliacion(int Value, string Label);
