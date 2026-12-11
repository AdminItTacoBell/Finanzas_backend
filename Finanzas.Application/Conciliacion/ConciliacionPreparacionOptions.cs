namespace Finanzas.Application.Conciliacion;

public sealed class ConciliacionPreparacionOptions
{
    public const string SectionName = "ConciliacionVentas";
    public bool PreparacionHabilitada { get; set; } = true;
    public bool MotorHabilitado { get; set; } = true;
    public decimal TasaIva { get; set; } = .12m;
    public decimal TasaRetencion { get; set; } = .15m;
    public bool VisaCruceSinAutorizacionHabilitado { get; set; } = true;
    public int VisaToleranciaDias { get; set; } = 1;
    public int VisaToleranciaMinutos { get; set; } = 15;
    public int VisaCobroPosteriorMinutos { get; set; } = 120;
    public int CredomaticDiasTransito { get; set; } = 1;
}
