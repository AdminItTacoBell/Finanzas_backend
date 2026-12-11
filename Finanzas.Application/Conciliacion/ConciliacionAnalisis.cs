namespace Finanzas.Application.Conciliacion;

public sealed record ConciliacionCrudoEntrada(string NombreArchivo, byte[] Contenido, DateTime? FechaDocumento = null);
public sealed record ConciliacionCrudoAnalisisResponse(string NombreArchivo, string Proveedor, string HuellaArchivo,
    string? FechaDocumento, string? FechaVentaInicio, string? FechaVentaFin, int FilasTransaccion,
    IReadOnlyList<string> Advertencias, ConciliacionNormalizacionResumen? Normalizacion = null);
public sealed record ConciliacionNormalizacionResumen(bool Valido, string VersionImportador, int Transacciones, int Lotes,
    decimal MontoBruto, decimal ComisionLotes, decimal NetoReportado, int ImportesRecuperados,
    IReadOnlyList<ConciliacionNormalizacionControl> Controles);
public sealed record ConciliacionNormalizacionControl(string Codigo, string Nivel, string Mensaje,
    string? Hoja, int? Fila, decimal? Esperado, decimal? Obtenido);
