namespace Finanzas.Domain.Auditoria;

/// <summary>
/// Bitacora inmutable de operaciones financieras relevantes fuera del
/// expediente de liquidaciones, que conserva su auditoria especializada.
/// </summary>
public sealed class AuditoriaFinanciera
{
    public long IdAuditoriaFinanciera { get; set; }
    public string Modulo { get; set; } = string.Empty;
    public string Entidad { get; set; } = string.Empty;
    public string IdRegistro { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public string? EstadoAnteriorJson { get; set; }
    public string? EstadoNuevoJson { get; set; }
    public string? DetalleJson { get; set; }
    public string? Descripcion { get; set; }
    public int? UsuarioAccion { get; set; }
    public DateTime FechaAccion { get; set; }
    public string? IpOrigen { get; set; }
    public string? CorrelationId { get; set; }
}
