using Finanzas.Infrastructure.Conciliacion;
using Xunit;

namespace Finanzas.Tests.Conciliacion;

public sealed class ConciliacionMotorTests
{
    [Theory]
    [InlineData("VISANET", 1, "TARJETA_NO_COINCIDE")]
    [InlineData("CREDOMATIC", 2, "AUTORIZACION_MONTO")]
    public void PerfilFinanzasRespetaVentanaYAutorizacionNormalizada(string proveedor, int dias, string metodo)
    {
        var pago = P(auth: "000617", card: "4303");
        var fecha = pago.FechaNegocio.AddDays(dias);
        var banco = X(auth: "617", card: "3916") with { FechaVenta = fecha, FechaVentaOriginal = fecha };
        var pareja = Assert.Single(ConciliacionMotor.Cruzar(proveedor, [pago], [banco], reglasFinanzas: true).Parejas);
        Assert.Equal(metodo, pareja.Metodo);
        Assert.True(pareja.Validar);
        var fuera = banco with { FechaVentaOriginal = fecha.AddDays(1) };
        Assert.Empty(ConciliacionMotor.Cruzar(proveedor, [pago], [fuera], reglasFinanzas: true).Parejas);
    }

    [Theory]
    [InlineData(38, "000617", 71, "4303", "3916")]
    [InlineData(39, "000338", 90, "5274", "8913")]
    [InlineData(39, "198644", 51, "4487", "8104")]
    [InlineData(39, "000334", 50, "4610", "3449")]
    [InlineData(38, "000617", 71, null, "3916")]
    public void VisaNivelDosLocalizaLaParejaIdentificadaAunqueLaTarjetaDifiera(
        int tienda, string autorizacion, int monto, string? tarjetaPos, string tarjetaVisa)
    {
        var pago = P(auth: autorizacion, card: tarjetaPos, amount: monto, store: tienda)
            with { IdFacturaPago = 71, Afiliacion = "011" };
        var otroPago = pago with { Id = 2, IdFacturaPago = 72, IdRestaurante = 2, Afiliacion = "022" };
        var banco = X(auth: autorizacion.TrimStart('0'), card: tarjetaVisa, amount: monto, store: tienda)
            with { IdFacturaPagoDiaNegocio = 71, Afiliacion = "11" };
        var otroBanco = banco with { Id = 2, IdFacturaPagoDiaNegocio = 72, IdRestaurante = 2, Afiliacion = "22" };
        var cruce = ConciliacionMotor.Cruzar("VISANET", [otroPago, pago], [banco, otroBanco], visaSoloAutorizacion: true);
        Assert.Equal(2, cruce.Parejas.Count);
        Assert.All(cruce.Parejas, pareja =>
        {
            Assert.Equal(pareja.IdPago, pareja.IdExterno);
            Assert.Equal("TARJETA_NO_COINCIDE", pareja.Metodo);
            Assert.True(pareja.Validar);
            Assert.True(pareja.TarjetaDiferente);
        });
        Assert.Empty(cruce.InternosAmbiguos);
        Assert.Empty(cruce.ExternosAmbiguos);
    }

    [Fact]
    public void VisaNivelDosMantieneAmbiguosLosCobrosQueCompitenPorLaMismaVenta()
    {
        var venta = P(card: "1111") with { IdFacturaPago = 71, Afiliacion = "011" };
        var cobro = X(card: "2222") with { IdFacturaPagoDiaNegocio = 71, Afiliacion = "11" };
        var cruce = ConciliacionMotor.Cruzar("VISANET", [venta], [cobro, cobro with { Id = 2 }],
            visaSoloAutorizacion: true);
        Assert.Empty(cruce.Parejas);
        Assert.Contains(venta.Id, cruce.InternosAmbiguos);
        Assert.Equal(2, cruce.ExternosAmbiguos.Count);
    }

    [Theory]
    [InlineData("VISANET")]
    [InlineData("CREDOMATIC")]
    public void AutorizacionRepetidaEnDosTiendasLocalizaSoloLasParejasUnicas(string proveedor)
    {
        var uno = P(store: 1) with { IdFacturaPago=71, Afiliacion="011" };
        var dos = P(2, store: 2) with { IdFacturaPago=72, Afiliacion="022" };
        var bancoUno = X(store: 1) with { IdFacturaPagoDiaNegocio=71, Afiliacion="11" };
        var bancoDos = X(2, store: 2) with { IdFacturaPagoDiaNegocio=72, Afiliacion="22" };
        var cruce = ConciliacionMotor.Cruzar(proveedor,[uno,dos],[bancoDos,bancoUno],visaSoloAutorizacion:true);
        Assert.Equal(2,cruce.Parejas.Count);
        Assert.All(cruce.Parejas, pareja => Assert.Equal(pareja.IdPago,pareja.IdExterno));
        Assert.Empty(cruce.InternosAmbiguos);
    }

    [Fact] public void VisaSoloAutorizacionExigeUnNumeroUnicoPorFechaDeOperacion()
    {
        var p=P(auth:"000492",card:null) with { IdFacturaPago=77 };
        var x=X(auth:"492",card:null) with { IdFacturaPagoDiaNegocio=77 };
        ConciliacionCruceMotor Cruce(ConciliacionPagoMotor[] pos,ConciliacionExternoMotor[] banco)=>
            ConciliacionMotor.Cruzar("VISANET",pos,banco,visaSoloAutorizacion:true);
        var pareja=Assert.Single(Cruce([p],[x]).Parejas);
        Assert.Equal("AUTORIZACION_UNICA",pareja.Metodo);
        Assert.False(pareja.Validar);
        Assert.Empty(Cruce([p],[x with{Autorizacion=null}]).Parejas);
        Assert.Empty(Cruce([p with{Autorizacion="000000"}],[x with{Autorizacion="0"}]).Parejas);
        Assert.Empty(Cruce([p],[x with{IdFacturaPagoDiaNegocio=88}]).Parejas);
        var repetida=Cruce([p],[x,x with{Id=2,IdArchivo=2,Monto=50,Tarjeta="7788"}]);
        Assert.Empty(repetida.Parejas);
        Assert.Single(repetida.InternosAmbiguos);
        Assert.Equal(2,repetida.ExternosAmbiguos.Count);
        var dosInternas=Cruce([p,p with{Id=2,IdFacturaPago=88,Monto=33}],[x]);
        Assert.Empty(dosInternas.Parejas);
        Assert.Equal(2,dosInternas.InternosAmbiguos.Count);
        var manana=p with{Id=2,IdFacturaPago=88,FechaNegocio=Day.AddDays(1),Operacion=p.Operacion!.Value.AddDays(1)};
        Assert.Equal(2,Cruce([p,manana],[x,x with{Id=2,FechaVenta=manana.FechaNegocio,IdFacturaPagoDiaNegocio=88}]).Parejas.Count);
    }
    [Fact] public void CredomaticSinTarjeta_NoInventaUnaDiferenciaDeTarjetas()
    {
        var missing=Assert.Single(ConciliacionMotor.Cruzar("CREDOMATIC",[P(card:null)],[X()]).Parejas);
        Assert.False(missing.TarjetaDiferente);Assert.False(missing.Validar);
        var different=Assert.Single(ConciliacionMotor.Cruzar("CREDOMATIC",[P(card:"4444")],[X(card:"5555")]).Parejas);
        Assert.True(different.TarjetaDiferente);Assert.True(different.Validar);
    }
    [Fact] public void VisaSinAutorizacion_PuedeDeshabilitarseSinCambiarCredomatic()
    {
        var rules = new Finanzas.Application.Conciliacion.ConciliacionPreparacionOptions { VisaCruceSinAutorizacionHabilitado = false };
        Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [P(auth:null)], [X()], rules:rules).Parejas);
        Assert.Single(ConciliacionMotor.Cruzar("VISANET", [P()], [X()], rules:rules).Parejas);
        Assert.Single(ConciliacionMotor.Cruzar("CREDOMATIC", [P(auth:null)], [X()], rules:rules).Parejas);
    }
    [Fact] public void VisaVentanasConfigurables_RespetanLimitesEIdentidad()
    {
        var rules = new Finanzas.Application.Conciliacion.ConciliacionPreparacionOptions { VisaToleranciaMinutos = 5, VisaCobroPosteriorMinutos = 30, VisaToleranciaDias = 0 };
        Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [P(auth:null)], [X(minutes:31)], rules:rules).Parejas);
        Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [P(auth:null)], [X(minutes:-6)], rules:rules).Parejas);
        Assert.Equal("COBRO_POSTERIOR", Assert.Single(ConciliacionMotor.Cruzar("VISANET", [P(auth:null)], [X(minutes:6)], rules:rules).Parejas).Metodo);
        Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [P()], [X() with { FechaVenta=Day.AddDays(1) }], rules:rules).Parejas);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CredomaticEmpateDeHoraMarcaValidarYEsEstable(bool invertir)
    {
        var a = X(id: 77, auth: null);
        var b = X(id: 78, auth: null);
        var resultado = ConciliacionMotor.Cruzar("CREDOMATIC", [P(auth: null)],
            invertir ? [b, a] : [a, b], reglasFinanzas: true);
        var pareja = Assert.Single(resultado.Parejas);
        Assert.Equal(a.Id, pareja.IdExterno);
        Assert.True(pareja.Validar);
    }

    private static readonly DateTime Day = new(2026, 10, 1);
    private static ConciliacionPagoMotor P(long id = 1, string? auth = "123", string? card = "1234", decimal amount = 100, int store = 1, bool delivery = false) =>
        new(id, store, Day, Day.AddHours(12), amount, auth, card, delivery);
    private static ConciliacionExternoMotor X(long id = 1, string? auth = "123", string? card = "1234", decimal amount = 100,
        int? store = 1, int minutes = 0, bool shared = false) =>
        new(id, 1, Day, Day.AddHours(12).AddMinutes(minutes), amount, auth, card, store, null, shared, "123456", false);

    [Fact] public void VisaExacta_UsaTiendaDeVentaNoLaTerminal()
    {
        var r = ConciliacionMotor.Cruzar("VISANET", [P(store: 35)], [X(store: 88)]);
        var pair = Assert.Single(r.Parejas);
        Assert.Equal("EXACTA", pair.Metodo); Assert.Equal(0, pair.Diferencia); Assert.True(pair.TiendaDiferente);
    }
    [Fact] public void VisaTarjetaCero_NoEsExacta()
    {
        var pair = Assert.Single(ConciliacionMotor.Cruzar("VISANET", [P(card: "0000")], [X(card: "0000")]).Parejas);
        Assert.Equal("TARJETA_NO_COINCIDE", pair.Metodo); Assert.True(pair.Validar);
    }
    [Fact] public void VisaNoCruzaMontosDiferentesPorAutorizacionSola() =>
        Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [P(amount: 54.01m)], [X(amount: 54)]).Parejas);
    [Fact] public void VisaMadrugadaVinculaSoloElPagoIdentificadoYConservaLaFechaOriginal()
    {
        var operacion=Day.AddDays(1).AddMinutes(31);
        var pos=P(auth:"819000",card:null,amount:20) with {IdFacturaPago=71,Operacion=operacion,Afiliacion="01012315"};
        var banco=X(auth:"819000",amount:20) with {IdFacturaPagoDiaNegocio=71,FechaVentaOriginal=operacion.Date,
            Operacion=operacion.AddSeconds(113),Afiliacion="1012315"};
        var otra=pos with {Id=2,IdFacturaPago=72,Operacion=banco.Operacion};
        var pareja=Assert.Single(ConciliacionMotor.Cruzar("VISANET",[pos,otra],[banco]).Parejas);
        Assert.Equal(pos.Id,pareja.IdPago);Assert.Equal("MADRUGADA_SIN_TARJETA_POS",pareja.Metodo);
        Assert.False(pareja.TarjetaDiferente);
        foreach(var incompatible in new[]{banco with{Afiliacion="999"},banco with{IdRestaurante=null},banco with{Compartido=true},
            banco with{Operacion=operacion.AddMinutes(16)},banco with{Autorizacion="359332"}})
            Assert.Empty(ConciliacionMotor.Cruzar("VISANET",[pos],[incompatible]).Parejas);
    }
    [Theory] [InlineData("VISANET", 15, "TB_FECHA_HORA_MONTO")] [InlineData("VISANET", 120, "COBRO_POSTERIOR")]
    [InlineData("CREDOMATIC", 30, "TB_FECHA_HORA_MONTO")] [InlineData("CREDOMATIC", 120, "TB_FECHA_MONTO_HORA_APROX")]
    public void VentanasMD_SinAutorizacion(string provider, int minutes, string method)
        => Assert.Equal(method, Assert.Single(ConciliacionMotor.Cruzar(provider, [P(auth: null)], [X(minutes: minutes)]).Parejas).Metodo);
    [Fact] public void CredomaticMontoDifiere_ConservaCentavosYAdvertencia()
    {
        var pair = Assert.Single(ConciliacionMotor.Cruzar("CREDOMATIC", [P(amount: 54.01m, card: null)], [X(amount: 54, card: null, minutes: 59)]).Parejas);
        Assert.Equal("AUTORIZACION_MONTO_DIFIERE", pair.Metodo); Assert.Equal(.01m, pair.Diferencia); Assert.True(pair.Validar);
    }
    [Fact] public void CredomaticMontoDifiere_NoCruzaOtraTienda()
        => Assert.Empty(ConciliacionMotor.Cruzar("CREDOMATIC", [P(amount: 100)], [X(amount: 500, store: 2)]).Parejas);

    [Theory]
    [InlineData(0.99, true)]
    [InlineData(1.00, true)]
    [InlineData(1.01, false)]
    [InlineData(-1.01, false)]
    public void CredomaticMontoDifiere_RespetaElQuetzalDeTolerancia(decimal diferencia, bool coincide)
    {
        var resultado = ConciliacionMotor.Cruzar("CREDOMATIC", [P(amount: 100, card: null)],
            [X(amount: 100 + diferencia, card: null, minutes: 59)], reglasFinanzas: true);
        Assert.Equal(coincide, resultado.Parejas.Count == 1);
    }

    [Fact] public void CredomaticGuionNoCuentaComoAutorizacion()
    {
        var resultado = ConciliacionMotor.Cruzar("CREDOMATIC", [P(auth: "-")], [X(auth: "-", store: 2)], reglasFinanzas: true);
        Assert.Empty(resultado.Parejas);
    }
    [Theory] [InlineData(true, 1)] [InlineData(false, 0)]
    public void SharedDelivery_ExigeDestinoReal(bool delivery, int expected)
        => Assert.Equal(expected, ConciliacionMotor.Cruzar("CREDOMATIC", [P(auth: null, delivery: delivery)], [X(shared: true, store: null, minutes: 20)]).Parejas.Count);
    [Fact] public void EmpateReal_NoLoResuelvePorIdNiPorOrdenDeArchivo()
    {
        foreach (var rows in new[] { new[] { X(1), X(2) }, new[] { X(2), X(1) } })
        {
            var r = ConciliacionMotor.Cruzar("VISANET", [P()], rows);
            Assert.Empty(r.Parejas); Assert.Contains(1L, r.InternosAmbiguos); Assert.Equal(2, r.ExternosAmbiguos.Count);
        }
    }
    [Fact] public void ParejasUnoAUnoYDeterministas()
    {
        var payments = new[] { P(1), P(2) with { Operacion = Day.AddHours(13) } };
        var external = new[] { X(1, minutes: 2), X(2, minutes: 61) };
        var a = ConciliacionMotor.Cruzar("CREDOMATIC", payments, external).Parejas.OrderBy(r => r.IdPago).ToArray();
        var b = ConciliacionMotor.Cruzar("CREDOMATIC", Enumerable.Reverse(payments).ToArray(), Enumerable.Reverse(external).ToArray())
            .Parejas.OrderBy(r => r.IdPago).ToArray();
        Assert.Equal(a, b); Assert.Equal(2, a.Length); Assert.Equal(2, a.Select(r => r.IdExterno).Distinct().Count());
    }
    [Fact] public void OtroTipoCredomatic_NoSeAsumeVenta()
        => Assert.Empty(ConciliacionMotor.Cruzar("CREDOMATIC", [P()], [X() with { EsVenta = false }]).Parejas);
    [Fact] public void SinDatos_NoInventaParejas() => Assert.Empty(ConciliacionMotor.Cruzar("VISANET", [], [X()]).Parejas);
    [Fact] public void Credomatic_OrdenLiquidacionEsNumericoNoAlfabetico()
    {
        var result=ConciliacionMotor.Cruzar("CREDOMATIC",[P(auth:null)],[X(1) with{Liquidacion="10"},X(2) with{Liquidacion="2"}]);
        Assert.Equal(2,Assert.Single(result.Parejas).IdExterno);
    }
    [Fact] public void MejorCandidatoEmpatado_NoEscogeOtroPeor()
    {
        var result=ConciliacionMotor.Cruzar("VISANET",[P()],[X(1),X(2),X(3,minutes:10)]);
        Assert.Empty(result.Parejas);Assert.Contains(1L,result.InternosAmbiguos);
    }
    [Theory][InlineData("VISANET")][InlineData("CREDOMATIC")]
    public void Madrugada_CruzaPorDiaNegocioAsignadoConservandoTimestampOriginal(string provider)
    {
        var payment=P() with{FechaNegocio=Day.Date.AddDays(-1),Operacion=Day.Date.AddHours(1)};
        var external=X() with{FechaVenta=payment.FechaNegocio,FechaVentaOriginal=Day.Date,Operacion=payment.Operacion};
        Assert.Single(ConciliacionMotor.Cruzar(provider,[payment],[external]).Parejas);
        var ambiguous=external with{DiaNegocioAmbiguo=true};
        var result=ConciliacionMotor.Cruzar(provider,[payment],[ambiguous]);
        Assert.Empty(result.Parejas);Assert.Contains(ambiguous.Id,result.ExternosAmbiguos);
    }
}
