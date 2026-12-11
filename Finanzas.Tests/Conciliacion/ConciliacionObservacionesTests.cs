using Finanzas.Infrastructure.Conciliacion;
using Xunit;
namespace Finanzas.Tests.Conciliacion;
public class ConciliacionObservacionesTests
{
    [Theory]
    [InlineData("4303", "4303")]
    [InlineData("0000", "sin dato")]
    [InlineData(null, "sin dato")]
    [InlineData("1234567890123456", "sin dato")]
    public void ObservacionNivelDosMuestraSoloLosUltimosCuatro(string? tarjeta, string esperado)
    {
        var pareja = new ConciliacionParejaMotor(1, 2, "TARJETA_NO_COINCIDE", 0, 4, true, true, false);
        var texto = ConciliacionObservaciones.Pareja(pareja, tarjeta, "3916");
        Assert.Contains($"BellConnect ({esperado})", texto);
        Assert.Contains("Visanet (3916)", texto);
        Assert.DoesNotContain("1234567890123456", texto);
    }

    [Theory]
    [InlineData("EXACTA. Diferencia: 0.00.","Coincidencia exacta.")]
    [InlineData("EXACTA. Diferencia: -0.00.","Coincidencia exacta.")]
    [InlineData("AUTORIZACION_MONTO - validar. Diferencia: 0.00.","Coinciden autorización y monto; requiere revisión.")]
    [InlineData("AUTORIZACION_MONTO_DIFIERE - validar. Diferencia: -5.50.","La autorización coincide, pero el monto difiere (diferencia: -5.50); requiere revisión.")]
    [InlineData("TB_FECHA_MONTO_HORA_APROX. Diferencia: 0,00.","Coincidencia por tienda, fecha y monto con hora aproximada.")]
    [InlineData("Observación específica. Diferencia: 10.00.","Observación específica. Diferencia: 10.00.")]
    [InlineData("OTRO_METODO. Diferencia: 0.00.","OTRO_METODO. Diferencia: 0.00.")]
    public void TextoFinanciero_ResumeSinOcultarAdvertenciasNiDiferencias(string original,string expected)
        =>Assert.Equal(expected,ConciliacionObservaciones.TextoFinanciero(original));
    private static readonly DateTime Day=new(2026,10,1,12,0,0);
    private static ConciliacionPagoMotor Pago()=>new(1,1,Day.Date,Day,12.50m,"123","1234",false);
    private static ConciliacionExternoMotor Externo()=>new(1,1,Day.Date,Day.AddMinutes(5),12.50m,"456","5678",1,null,false,null,false);
    [Fact] public void CentavosSinAutorizacionYReferencia_SugiereVerificarSinConfirmarFaltante()
    {
        var text=ConciliacionObservaciones.Visa(Pago() with{Autorizacion=null},[],"Sin cruce");
        Assert.Contains("sin numero de autorizacion ni referencia",text);Assert.Contains("validar",text);
    }
    [Fact] public void MismaTarjetaMontoOtraAutorizacion_SoloHipotesis()
    {
        var text=ConciliacionObservaciones.Visa(Pago(),[Externo() with{Tarjeta="1234"}],"Sin cruce");
        Assert.Contains("Posible duplicado",text);Assert.Contains("no es una conclusion automatica",text);
    }
    [Fact] public void OtraTarjetaMinutosDespues_IncluyeAutorizacionYHora()
    {
        var text=ConciliacionObservaciones.Visa(Pago(),[Externo()],"Sin cruce");
        Assert.Contains("Posible intento",text);Assert.Contains("456",text);Assert.Contains("12:05:00",text);
        Assert.Equal("Sin cruce",ConciliacionObservaciones.Visa(Pago(),[Externo() with{Operacion=Day.AddHours(1)}],"Sin cruce"));
    }
}
