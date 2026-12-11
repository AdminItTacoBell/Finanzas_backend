namespace Finanzas.Application.Liquidaciones;

public sealed record FacturaSatDetalleImpuesto(string NombreCorto, string? CodigoUnidadGravable,
    decimal MontoGravable, decimal MontoImpuesto);

public sealed record FacturaSatDetalleItem(int IdFacturaSatDetalle, int NumeroLinea, string? BienOServicio,
    decimal Cantidad, string? UnidadMedida, string Descripcion, decimal PrecioUnitario, decimal Precio,
    decimal Descuento, decimal TotalLinea, IReadOnlyList<FacturaSatDetalleImpuesto> Impuestos);

public interface IFacturaSatDetalle
{
    Task<IReadOnlyList<FacturaSatDetalleItem>> ObtenerAsync(int idFacturaSat, CancellationToken ct);
}
