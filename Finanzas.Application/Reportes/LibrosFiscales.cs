using Finanzas.Application.Common;

namespace Finanzas.Application.Reportes;

public sealed record ReporteLibroVentasDetalleResponse(
    DateTime FechaOperacion,
    int Dia,
    string TipoDocumento,
    string SerieDocumento,
    int CorrelativoDesde,
    int CorrelativoHasta,
    int TotalDocumentos,
    decimal MontoTotal);

public sealed record ReporteLibroVentasResumenSerieResponse(
    string SerieDocumento,
    int Inicial,
    int Final,
    int TotalDocumentos,
    decimal VentaBienes,
    decimal Iva,
    decimal Total);

public sealed record ReporteLibroVentasAnuladaSerieResponse(
    string SerieDocumento,
    int TotalDocumentos,
    decimal VentaBienes,
    decimal Iva,
    decimal Total);

public sealed record ReporteLibroVentasResponse(
    long IdLibroVentaPeriodo,
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    string? NombreGenerado,
    string? RazonSocial,
    string? Direccion1,
    string? DireccionFiscal,
    string? Nit,
    int FolioInicial,
    int FolioFinal,
    int Mes,
    int Anio,
    DateTime FechaInicio,
    DateTime FechaFin,
    DateTime UltimaGeneracion,
    int TotalFacturasMes,
    IReadOnlyList<ReporteLibroVentasDetalleResponse> Detalles,
    IReadOnlyList<ReporteLibroVentasResumenSerieResponse> ResumenVentas,
    IReadOnlyList<ReporteLibroVentasAnuladaSerieResponse> FacturasAnuladas);

public sealed record ReporteLibroVentasLoteResponse(
    int Mes,
    int Anio,
    int TotalTiendas,
    IReadOnlyList<ReporteLibroVentasResponse> Libros);

public sealed record LibroComprasGenerado(int Mes, int Anio, int FolioInicial, string? NombreArchivoOrigen);

public sealed record ImporteLibroVentas(long Documentos, decimal Bienes, decimal Iva, decimal Total)
{
    public static ImporteLibroVentas Sumar(IEnumerable<ImporteLibroVentas> filas) =>
        filas.Aggregate(new ImporteLibroVentas(0, 0, 0, 0), (total, fila) =>
            new(total.Documentos + fila.Documentos, total.Bienes + fila.Bienes, total.Iva + fila.Iva, total.Total + fila.Total));
}

public sealed record ResumenLibroVentasTienda(int CodigoRestaurante, string Nombre, ImporteLibroVentas? Ventas,
    ImporteLibroVentas? NotasCredito);

public sealed record ResumenLibroVentasResponse(int Mes, int Anio, IReadOnlyList<ResumenLibroVentasTienda> Tiendas,
    ImporteLibroVentas TotalVentas, ImporteLibroVentas TotalNotasCredito);

public sealed record ReporteLibroVentasHistorialFilaResponse(
    long IdLibroVentaPeriodo, int IdRestaurante, int CodigoRestaurante, string NombreRestaurante,
    int Mes, int Anio, int FolioInicial, int FolioFinal, int EstadoLibro, DateTime UltimaGeneracion,
    int TotalFacturasMes, int TotalSeriesVenta, int TotalNotasCredito);

public sealed record ReporteLibroVentasHistorialResponse(int? Mes, int? Anio, int TotalTiendas,
    int TotalFacturasMes, int TotalSeriesVenta, int TotalNotasCredito, IReadOnlyList<ReporteLibroVentasHistorialFilaResponse> Registros);

public interface ILibrosFiscales
{
    Task<ReporteLibroVentasLoteResponse> GenerarVentasAsync(int mes, int anio, int? folioInicial,
        int[] tiendas, ContextoOperacion solicitud, CancellationToken ct);
    Task RegistrarComprasAsync(LibroComprasGenerado libro, ContextoOperacion solicitud, CancellationToken ct);
    Task<ResumenLibroVentasResponse> ObtenerResumenAsync(int mes, int anio, int[] tiendas, CancellationToken ct);
    Task<ReporteLibroVentasHistorialResponse> ObtenerHistorialAsync(int? mes, int? anio, int[] tiendas, CancellationToken ct);
}
