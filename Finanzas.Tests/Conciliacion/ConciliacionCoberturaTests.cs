using Finanzas.Infrastructure.Conciliacion;
using Xunit;
namespace Finanzas.Tests.Conciliacion;
public class ConciliacionCoberturaTests
{
    private static readonly DateTime Dia = new(2026, 11, 26);
    private static ConciliacionExternoMotor Venta(int tienda, DateTime hora) =>
        new(1, 1, Dia, hora, 10, null, null, tienda, null, false, null, false);

    // MD Visanet 5.4: la cobertura es la última venta liquidada en los archivos recibidos, no la de cada tienda.
    [Fact] public void Visanet_PendienteHastaLaUltimaVentaCubiertaPorLasLiquidaciones()
    {
        var ultima = Dia.AddHours(23).AddMinutes(59);
        var cobertura = new ConciliacionCobertura("VISANET", new HashSet<DateTime>(), 1);
        cobertura.Registrar(Venta(31, Dia.AddHours(22).AddMinutes(53)));
        cobertura.Registrar(Venta(27, ultima));
        cobertura.Registrar(Venta(31, Dia.AddDays(1).AddHours(1)) with { EsVenta = false });
        Assert.Equal(ultima, cobertura.UltimaVentaCubierta);
        // Venta de TB31 posterior a su última liquidada: ya no queda en espera para siempre.
        Assert.True(cobertura.Cubre(Dia, Dia.AddHours(23).AddMinutes(30)));
        // Tienda sin ninguna venta liquidada ese día.
        Assert.True(cobertura.Cubre(Dia, Dia.AddHours(12)));
        Assert.True(cobertura.Cubre(Dia, ultima));
        Assert.False(cobertura.Cubre(Dia.AddDays(1), Dia.AddDays(1).AddMinutes(5)));
        // Sin hora: cubierta solo si su día es anterior al de la última venta cubierta.
        Assert.False(cobertura.Cubre(Dia, null));
        Assert.True(cobertura.Cubre(Dia.AddDays(-1), null));
    }

    [Fact] public void Visanet_SinLiquidacionesTodoQuedaEnEspera()
    {
        var cobertura = new ConciliacionCobertura("VISANET", new HashSet<DateTime>(), 1);
        Assert.Null(cobertura.UltimaVentaCubierta);
        Assert.False(cobertura.Cubre(Dia, Dia.AddHours(10)));
    }

    // MD Credomatic 5.1: la venta del día D se espera en D+1 (formato elegido); la tolerancia D+N es configurable.
    [Fact] public void Credomatic_PorRevisarAlRecibirD1()
    {
        var day = new DateTime(2026, 10, 25); var dates = new HashSet<DateTime>();
        var cobertura = new ConciliacionCobertura("CREDOMATIC", dates, 1);
        Assert.False(cobertura.Cubre(day, day.AddHours(23)));
        dates.Add(day.AddDays(1));
        // Sin depender de la hora de la última operación liquidada de la tienda.
        Assert.True(cobertura.Cubre(day, day.AddHours(23).AddMinutes(59)));
        Assert.Equal(day.AddDays(1), cobertura.FechaDocumentoLimite(day));
    }

    [Fact] public void Credomatic_ToleranciaD3ExigeLosTresDocumentos()
    {
        var day = new DateTime(2026, 10, 25); var dates = new HashSet<DateTime> { day.AddDays(1) };
        var cobertura = new ConciliacionCobertura("CREDOMATIC", dates, 3);
        Assert.False(cobertura.Cubre(day, day.AddHours(12)));
        dates.Add(day.AddDays(3)); Assert.False(cobertura.Cubre(day, day.AddHours(12)));
        dates.Add(day.AddDays(2)); Assert.True(cobertura.Cubre(day, day.AddHours(12)));
        Assert.Equal(day.AddDays(3), cobertura.FechaDocumentoLimite(day));
    }

    [Fact] public void Credomatic_ToleranciaInvalidaSeTrataComoD1()
    {
        var cobertura = new ConciliacionCobertura("CREDOMATIC", new HashSet<DateTime>(), 0);
        Assert.Equal(1, cobertura.DiasTransito);
    }
}
