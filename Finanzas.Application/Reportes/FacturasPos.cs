namespace Finanzas.Application.Reportes;

public sealed record FacturaResponse(
    long IdFactura,
    long NoFactura,
    string Serie,
    DateTime Fecha,
    TimeSpan? Hora,
    DateTime? BussinesDay,
    int? CodigoCajero,
    string? NombreCajero,
    int? CodigoGerente,
    string? NombreGerente,
    decimal MontoTotal,
    decimal MontoDescuento,
    int CantidadLineas,
    int IdDestino,
    string? Nit,
    string? Cliente,
    int IdEstadoFactura,
    int IdRestaurante,
    int CodigoRestaurante,
    int IdPuntoVenta,
    int Estado,
    string TipoPago);

public sealed record FacturaDetalleResponse(
    int IdFacturaDetalle,
    long IdFactura,
    int IdProducto,
    int? CodigoProducto,
    string? NombreProducto,
    int Cantidad,
    decimal Precio,
    decimal Subtotal,
    int? CodigoDescuento,
    decimal MontoDescuento,
    int? EstadoLinea,
    int Estado);

public sealed record FacturaPagoResponse(
    int IdFacturaPago,
    long IdFactura,
    int IdTipoPago,
    string TipoPago,
    decimal Monto,
    string? Autorizacion,
    string? Referencia,
    string? NoCourierOrder,
    decimal? Tarjeta,
    string? Afiliacion,
    int Estado);

public sealed record PaginaFacturasPos(
    IReadOnlyList<FacturaResponse> Items, int Page, int PageSize, int TotalCount, int TotalPages);

public sealed record ConsultaFacturasPos(
    int Page, int PageSize, DateOnly? FechaDesde, DateOnly? FechaHasta, int[] IdsRestaurante,
    int[] IdsPuntoVenta, string? SearchTerm, long? NumeroFactura, decimal? MontoBusqueda, int[] IdsTipoPago);

public sealed record ConsultaFacturaPos(long IdFactura, int[] IdsRestaurante);

public interface IFacturasPos
{
    Task<PaginaFacturasPos> ObtenerPaginaAsync(ConsultaFacturasPos consulta, CancellationToken cancellationToken);
    Task<FacturaResponse?> ObtenerEncabezadoAsync(ConsultaFacturaPos consulta, CancellationToken cancellationToken);
    Task<IReadOnlyList<FacturaDetalleResponse>> ObtenerDetalleAsync(ConsultaFacturaPos consulta, CancellationToken cancellationToken);
    Task<IReadOnlyList<FacturaPagoResponse>> ObtenerPagosAsync(ConsultaFacturaPos consulta, CancellationToken cancellationToken);
}
