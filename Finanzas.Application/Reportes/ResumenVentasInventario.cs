namespace Finanzas.Application.Reportes;

public sealed record ResumenVentasInventarioFila(
    DateTime Fecha, int IdRestaurante, int CodigoRestaurante, string NombreRestaurante,
    decimal PorcentajeIva, long TransaccionesBuenas, long TransaccionesAnuladas,
    long TransaccionesTotal, decimal VentaTotal, decimal VentaNeta, decimal Descuentos,
    decimal MontoAnulado);

public interface IResumenVentasInventario
{
    Task<IReadOnlyList<ResumenVentasInventarioFila>> ConsultarResumenInventarioAsync(
        DateOnly desde, DateOnly hasta, int idPais, IReadOnlyCollection<int> idsRestaurante, CancellationToken ct);
}
