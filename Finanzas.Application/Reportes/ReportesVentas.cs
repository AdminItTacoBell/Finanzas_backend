namespace Finanzas.Application.Reportes;

public sealed record DepositoReporteFila(
    int IdDeposito,
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    DateTime Fecha,
    string NoBoleta,
    decimal MontoBoleta,
    string NoBolsa,
    string NoVoucher,
    string Banco,
    string? HoraCorteRetiro);

public sealed record VentaEfectivoReporteFila(
    int IdRestaurante,
    int CodigoRestaurante,
    string NombreRestaurante,
    decimal VentaEfectivo,
    decimal TotalDepositos,
    decimal Diferencia);

public sealed record VentaTotalReporteFila
{
    public int IdRestaurante { get; init; }
    public int CodigoRestaurante { get; init; }
    public string NombreRestaurante { get; init; } = string.Empty;
    public int TotalFacturas { get; init; }
    public decimal MontoDescuento { get; init; }
    public decimal VentaTotal { get; init; }
}

public sealed record VentaTarjetaReporteFila
{
    public int IdRestaurante { get; init; }
    public int CodigoRestaurante { get; init; }
    public string NombreRestaurante { get; init; } = string.Empty;
    public int IdTipoPago { get; init; }
    public string TipoPago { get; init; } = string.Empty;
    public int TotalTransacciones { get; init; }
    public decimal VentaTotal { get; init; }
}

public sealed record VentaVoucherReporteFila
{
    public int IdRestaurante { get; init; }
    public int CodigoRestaurante { get; init; }
    public string? NombreRestaurante { get; init; }
    public DateTime Fecha { get; init; }
    public string TipoPago { get; init; } = string.Empty;
    public decimal Monto { get; init; }
    public string? Autorizacion { get; init; }
    public string? Referencia { get; init; }
    public string? Afiliacion { get; init; }
    public string? TerminalId { get; init; }
    public string? Tarjeta { get; init; }
    public string? NombreCajero { get; init; }
    public DateTime? FechaHoraOperacion { get; init; }
}

public sealed record SobreConsolidadoReporteFila
{
    public int IdRestaurante { get; init; }
    public int CodigoRestaurante { get; init; }
    public string NombreRestaurante { get; init; } = string.Empty;
    public int TotalTransacciones { get; init; }
    public decimal VentaBruta { get; init; }
    public decimal Free { get; init; }
    public decimal DescuentoEmpleado { get; init; }
    public decimal VentaTotal { get; init; }
    public decimal Visanet { get; init; }
    public decimal Credomatic { get; init; }
    public decimal Uber { get; init; }
    public decimal Peya { get; init; }
    public decimal PeyaCourier { get; init; }
    public decimal Delivery { get; init; }
}

public interface IReportesVentas
{
    Task<IReadOnlyList<DepositoReporteFila>> ConsultarDepositosAsync(
        DateOnly desde,
        DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<VentaEfectivoReporteFila>> ConsultarVentasEfectivoAsync(
        DateOnly fecha,
        IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<VentaTotalReporteFila>> ConsultarTotalesAsync(DateOnly fecha,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<IReadOnlyList<VentaTarjetaReporteFila>> ConsultarTarjetaAsync(DateOnly fecha,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<IReadOnlyList<VentaTarjetaReporteFila>> ConsultarTarjetaCreditoAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<IReadOnlyList<VentaVoucherReporteFila>> ConsultarVoucherAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
    Task<IReadOnlyList<SobreConsolidadoReporteFila>> ConsultarSobreConsolidadoAsync(DateOnly desde, DateOnly hasta,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken);
}
