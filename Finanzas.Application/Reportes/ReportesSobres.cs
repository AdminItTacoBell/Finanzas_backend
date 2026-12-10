namespace Finanzas.Application.Reportes;

public sealed record ReporteSobreResumenResponse(
    int? IdSobre,
    int? IdCierreRestaurante,
    int? IdEstadoSobre,
    string? EstadoSobre,
    int? ValidadoPor,
    DateTime? FechaValidado,
    string? ObservacionValidacion,
    int? CerradoPor,
    DateTime? FechaCerrado,
    string? ObservacionCierre,
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    DateTime FechaOperacion,
    int TotalTransacciones,
    decimal VentaTotal,
    decimal Gaveta,
    decimal TicketPromedio,
    decimal VentaNeta,
    int FreeCnt,
    decimal FreeTot,
    int DesctoCnt,
    decimal DesctoTot,
    int CantDepositos,
    decimal TotalDepositos);

public sealed record ReporteSobreTipoPagoResponse(
    int IdTipoPago,
    string TipoPago,
    int TotalTransacciones,
    decimal MontoTotal);

public sealed record ReporteSobreDestinoResponse(
    int IdDestino,
    string Destino,
    int TotalTransacciones,
    decimal VentaTotal,
    decimal VentaNeta,
    decimal PorcentajeTransacciones);

public sealed record ReporteSobreIncidenciaResponse(
    int IdEstadoFactura,
    string EstadoFactura,
    int TotalTransacciones,
    decimal MontoTotal);

public sealed record ReporteSobreDepositoResponse(
    int IdDeposito,
    int? NoDepo,
    string? Boleta1,
    string? Boleta2,
    string? Bolsa,
    string? NombreCajero,
    string? Banco,
    decimal Deposito,
    decimal Efectivo,
    decimal Credomatic,
    decimal Visanet,
    decimal Sobrante,
    decimal Faltante);

public sealed record ReporteSobrePuntoVentaResponse(
    int IdPuntoVenta,
    int NoPuntoVenta,
    string TipoPuntoVenta,
    long? NoFacturaInicio,
    long? NoFacturaFin,
    int TotalTransacciones,
    decimal VentaTotal);

public sealed record ReporteSobreProductoResponse(
    int IdProducto,
    int CodigoProducto,
    string NombreProducto,
    int Cantidad,
    decimal MontoTotal,
    decimal PorcentajeVenta);

public sealed record ReporteSobreCajaRegistradoraResponse(
    int IdPuntoVenta,
    int NoPuntoVenta,
    string CajaRegistradora,
    int TotalTransacciones,
    decimal TotalDevoluciones,
    decimal TotalVenta);

public sealed record ReporteSobreAlertaResponse(
    string Tipo,
    decimal ValorActual,
    decimal Umbral,
    bool EsPorcentaje);

public sealed record ReporteSobreDescuadreDetalleResponse(
    string Concepto,
    int CierreCantidad,
    int FacturaCantidad,
    int DiferenciaCantidad,
    decimal CierreMonto,
    decimal FacturaMonto,
    decimal DiferenciaMonto);

public sealed record ReporteSobreDescuadreResponse(
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    DateTime FechaOperacion,
    bool TieneDescuadre,
    IReadOnlyList<ReporteSobreDescuadreDetalleResponse> Detalles);

public sealed record ReporteSobrePuntoVentaFiltroResponse(
    int CodigoCajero,
    string NombrePuntoVenta);

public sealed record ReporteSobreResponse(
    ReporteSobreResumenResponse Resumen,
    IReadOnlyList<ReporteSobreTipoPagoResponse> TiposPago,
    IReadOnlyList<ReporteSobreDestinoResponse> Destinos,
    IReadOnlyList<ReporteSobreIncidenciaResponse> Incidencias,
    IReadOnlyList<ReporteSobreDepositoResponse> Depositos,
    IReadOnlyList<ReporteSobreCajaRegistradoraResponse> VentasPorCajaRegistradora,
    IReadOnlyList<ReporteSobrePuntoVentaResponse> PuntosVenta,
    IReadOnlyList<ReporteSobreProductoResponse> Productos,
    IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse> PuntosVentaFiltro,
    ReporteSobrePuntoVentaFiltroResponse? PuntoVentaSeleccionado);

public sealed record ReporteSobreCatalogoFilaResponse(
    int? IdSobre,
    int? IdCierreRestaurante,
    int? IdEstadoSobre,
    string EstadoSobre,
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    DateTime FechaOperacion,
    int TotalTransacciones,
    decimal VentaTotal,
    decimal TicketPromedio,
    decimal VentaNeta,
    int CantDepositos,
    decimal TotalDepositos,
    int CantidadCierres,
    bool TieneDescuadre,
    IReadOnlyList<ReporteSobreAlertaResponse> Alertas);

public sealed record ReporteSobreCatalogoResponse(
    DateTime FechaInicio,
    DateTime FechaFin,
    int TotalTiendas,
    int TotalSobres,
    int TotalTransacciones,
    decimal VentaTotal,
    decimal VentaNeta,
    decimal TotalDepositos,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<ReporteSobreCatalogoFilaResponse> Sobres);

public interface IReportesSobres
{
    Task<ReporteSobreCatalogoResponse> GetSobresCatalogoAsync(DateTime fechaInicio, DateTime fechaFin,
        int page, int pageSize, IReadOnlyCollection<int> idsRestaurante,
        IReadOnlyCollection<string>? tiposAlerta, CancellationToken cancellationToken, bool cargarTodos);
    Task<ReporteSobreResponse> GetSobreAsync(int idCierreRestaurante, int? codigoCajero,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<ReporteSobreDescuadreResponse> GetSobreDescuadreAsync(int idCierreRestaurante,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse>> GetSobrePuntosVentaFiltroAsync(int idCierreRestaurante,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
}

public sealed class SobreNoDisponibleException(string mensaje) : Exception(mensaje);
