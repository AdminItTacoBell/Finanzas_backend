namespace Finanzas.Domain.IntegracionContable;

public sealed class IntegracionContableLote
{
    public int? CreadoPor { get; set; }
    public DateTime FechaCreado { get; set; }
    public int? ModificadoPor { get; set; }
    public DateTime? FechaModificado { get; set; }
    public int Estado { get; set; }

    public int IdIntegracionContableLote { get; set; }
    public string NumeroLote { get; set; } = string.Empty;
    public string OrigenIntegracion { get; set; } = string.Empty;
    public DateTime FechaTransaccion { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public string NombreArchivo { get; set; } = string.Empty;
    public string? RutaArchivo { get; set; }
    public int TotalLineas { get; set; }
    public decimal TotalDebito { get; set; }
    public decimal TotalCredito { get; set; }
    public int EstadoIntegracion { get; set; }
    public string? CorrelationId { get; set; }
    public string? MensajeResultado { get; set; }
    public string? CodigoResultado { get; set; }
    public string? DetalleError { get; set; }
    public string? RequestSoap { get; set; }
    public string? ResponseSoap { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public DateTime? FechaRespuesta { get; set; }
    public int IntentosEnvios { get; set; }

    public ICollection<IntegracionContableLoteLinea> Lineas { get; set; } = [];
}
