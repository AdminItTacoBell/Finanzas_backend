namespace Finanzas.Application.Reportes;

public sealed record SincronizacionInventarioConteos(
    long FacturasBellConnect,
    long AnuladasBellConnect,
    long SinDescarga,
    long AnuladasSinAnulacion,
    long AnuladasProcesadas,
    long DescargasRegistradas,
    long DescargasProcesadas,
    long DescargasPendientes,
    long DescargasEnProceso,
    long DescargasConError,
    long AnulacionesRegistradas,
    long AnulacionesProcesadas,
    long AnulacionesPendientes,
    long AnulacionesEnProceso,
    long AnulacionesConError)
{
    public static SincronizacionInventarioConteos Totalizar(IReadOnlyList<SincronizacionInventarioFila> filas) => new(
        filas.Sum(fila => fila.Conteos.FacturasBellConnect),
        filas.Sum(fila => fila.Conteos.AnuladasBellConnect),
        filas.Sum(fila => fila.Conteos.SinDescarga),
        filas.Sum(fila => fila.Conteos.AnuladasSinAnulacion),
        filas.Sum(fila => fila.Conteos.AnuladasProcesadas),
        filas.Sum(fila => fila.Conteos.DescargasRegistradas),
        filas.Sum(fila => fila.Conteos.DescargasProcesadas),
        filas.Sum(fila => fila.Conteos.DescargasPendientes),
        filas.Sum(fila => fila.Conteos.DescargasEnProceso),
        filas.Sum(fila => fila.Conteos.DescargasConError),
        filas.Sum(fila => fila.Conteos.AnulacionesRegistradas),
        filas.Sum(fila => fila.Conteos.AnulacionesProcesadas),
        filas.Sum(fila => fila.Conteos.AnulacionesPendientes),
        filas.Sum(fila => fila.Conteos.AnulacionesEnProceso),
        filas.Sum(fila => fila.Conteos.AnulacionesConError));
}

public sealed record SincronizacionInventarioFila(
    DateTime Fecha, int IdRestaurante, int? CodigoRestaurante,
    string NombreRestaurante, SincronizacionInventarioConteos Conteos)
{
    public decimal MontoBellConnect { get; init; }
    public decimal? MontoSyncProcesado { get; init; }
    public long FacturasSyncVigentes { get; init; }
    public long PayloadsSinMonto { get; init; }
    public long MontosPayloadDistintos { get; init; }
}

public sealed record SincronizacionInventarioResponse(
    DateTime FechaInicio, DateTime FechaFin,
    SincronizacionInventarioConteos Totales,
    IReadOnlyList<SincronizacionInventarioFila> Detalle);

public interface ISincronizacionInventario
{
    Task<IReadOnlyList<SincronizacionInventarioFila>> ConsultarSincronizacionAsync(
        DateOnly desde, DateOnly hasta, IReadOnlyCollection<int>? idsRestaurante, CancellationToken ct);
}

public sealed record ConciliacionReferenciaFactura(string NoFactura, string Serie);

public sealed record ConsultaConciliacionInventario(int IdRestaurante, DateTime Fecha,
    IReadOnlyList<ConciliacionReferenciaFactura>? Referencias = null);

public sealed record ConciliacionFacturaDetalle(long IdFactura, int IdRestaurante, string NoFactura, string Serie,
    DateTime? Fecha, DateTime? BussinesDay, decimal MontoTotal, bool Estado, bool Anulada,
    string VersionOrigen, string OperacionesJson);

public sealed record ConciliacionRepararItem(long IdFactura, string VersionEsperada);

public sealed record ConciliacionRepararRequest(Guid SolicitudId, string Motivo,
    IReadOnlyList<ConciliacionRepararItem> Facturas);

public sealed record ConciliacionReparacionResultado(long? IdReparacion, long IdFactura, long? IdFacturaInventarioSync,
    string? Operacion, string Estado, string? UltimoError);

public interface IConciliacionInventarioDetalle
{
    Task<IReadOnlyList<ConciliacionFacturaDetalle>> ConsultarDetalleAsync(
        ConsultaConciliacionInventario consulta, CancellationToken ct);

    Task<IReadOnlyList<ConciliacionReparacionResultado>> RepararAsync(
        ConciliacionRepararRequest solicitud, int idUsuario, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct);

    Task<IReadOnlyList<ConciliacionReparacionResultado>> ConsultarReparacionesAsync(
        Guid solicitudId, IReadOnlyCollection<int> idsPermitidos, CancellationToken ct);
}
