namespace Finanzas.Infrastructure.Conciliacion;

// Decide si una venta sin pago ya debió estar liquidada (Pendiente / Por revisar) o todavía espera documento
// (En espera / En tránsito). La cobertura es del documento recibido, nunca de la hora de cada tienda:
// una venta tardía o una tienda sin pagos ese día no deben quedar en tránsito para siempre.
internal sealed class ConciliacionCobertura(string proveedor, IReadOnlySet<DateTime> documentos, int diasTransitoCredomatic)
{
    private DateTime? ultimaVentaLiquidada;

    internal int DiasTransito { get; } = Math.Max(1, diasTransitoCredomatic);

    // Visanet MD 5.4: última venta cubierta por las liquidaciones recibidas (todas las tiendas).
    internal void Registrar(ConciliacionExternoMotor movimiento)
    {
        if (!movimiento.EsVenta || movimiento.Monto is null || movimiento.Operacion is not DateTime operacion) return;
        if (ultimaVentaLiquidada is null || operacion > ultimaVentaLiquidada) ultimaVentaLiquidada = operacion;
    }

    internal DateTime? UltimaVentaCubierta => proveedor == "VISANET" ? ultimaVentaLiquidada : null;

    internal DateTime FechaDocumentoLimite(DateTime dia) => dia.Date.AddDays(DiasTransito);

    internal bool Cubre(DateTime dia, DateTime? operacion)
    {
        if (proveedor == "VISANET")
            return ultimaVentaLiquidada is DateTime ultima &&
                (operacion is DateTime hora ? hora <= ultima : dia.Date < ultima.Date);
        // Credomatic MD 5.1: la venta del día D se espera en D+1 y, según la tolerancia configurada, hasta D+N.
        for (var d = 1; d <= DiasTransito; d++)
            if (!documentos.Contains(dia.Date.AddDays(d))) return false;
        return true;
    }
}
