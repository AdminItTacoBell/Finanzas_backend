namespace Finanzas.Application.Reportes;

public sealed record ReporteVentasUltimaFechaResponse(
    DateTime? FechaUltimaVenta);

public sealed record DashboardVentaDiariaResponse(
    DateTime Fecha,
    int TotalTransacciones,
    decimal VentaTotal);

public sealed record DashboardTopTiendaResponse(
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    int TotalTransacciones,
    decimal VentaTotal);

public sealed record DashboardVentaRestauranteResponse(
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    int TotalTransacciones,
    decimal VentaTotal);

public sealed record DashboardTopProductoResponse(
    int IdProducto,
    int CodigoProducto,
    string NombreProducto,
    int Cantidad,
    decimal MontoTotal);

public sealed record DashboardTiempoRealRestauranteResponse(
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    int TotalTransacciones,
    decimal VentaTotal);

public sealed record DashboardTiempoRealResponse(
    DateTime BussinesDayActual,
    DateTime InicioMesActual,
    decimal VentaTotalDiaActual,
    decimal VentaTotalMesActual,
    int TotalTransacciones,
    IReadOnlyList<DashboardTiempoRealRestauranteResponse> VentasPorRestaurante);

public sealed record DashboardFinanzasResponse(
    DateTime FechaInicio,
    DateTime FechaFin,
    int TotalTiendas,
    int TotalTransacciones,
    decimal VentaTotal,
    decimal TicketPromedio,
    decimal VentaTotalDiaActual,
    decimal VentaTotalMesActual,
    decimal VentaTotalAnioActual,
    IReadOnlyList<DashboardVentaDiariaResponse> VentasPorDia,
    IReadOnlyList<DashboardVentaRestauranteResponse> VentasPorRestaurante,
    IReadOnlyList<DashboardTopTiendaResponse> TopTiendas,
    IReadOnlyList<DashboardTopProductoResponse> ProductosMasVendidos);

public interface IDashboardVentas
{
    Task<ReporteVentasUltimaFechaResponse> GetUltimaFechaVentasAsync(IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<DashboardFinanzasResponse> GetDashboardAsync(DateTime fechaInicio, DateTime fechaFin,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken, bool incluirProductos);
    Task<IReadOnlyList<DashboardTopProductoResponse>> GetDashboardProductosAsync(DateTime fechaInicio,
        DateTime fechaFin, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<DashboardTiempoRealResponse> GetDashboardTiempoRealAsync(DateTime businessDayActual,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
}
