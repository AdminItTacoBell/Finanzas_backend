namespace Finanzas.Domain.IntegracionContable;

public sealed class IntegracionContableLoteLinea
{
    public int? CreadoPor { get; set; }
    public DateTime FechaCreado { get; set; }
    public int? ModificadoPor { get; set; }
    public DateTime? FechaModificado { get; set; }
    public int Estado { get; set; }

    public int IdIntegracionContableLoteLinea { get; set; }
    public int IdIntegracionContableLote { get; set; }
    public int OrdenLinea { get; set; }
    public string NumeroCuenta { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public decimal MontoDebito { get; set; }
    public decimal MontoCredito { get; set; }

    public IntegracionContableLote? Lote { get; set; }
}
