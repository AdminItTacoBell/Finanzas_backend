using System.Globalization;
using System.Text.RegularExpressions;

namespace Finanzas.Infrastructure.Conciliacion;

internal static class ConciliacionObservaciones
{
    internal static string Pareja(ConciliacionParejaMotor pareja, string? tarjetaPos, string? tarjetaBanco)
    {
        if (pareja.Metodo == "TARJETA_NO_COINCIDE")
        {
            static string UltimosCuatro(string? valor) =>
                valor is { Length: 4 } && valor != "0000" && valor.All(char.IsAsciiDigit) ? valor : "sin dato";
            return $"Coinciden autorización, fecha y monto. Últimos cuatro en BellConnect ({UltimosCuatro(tarjetaPos)}) y en Visanet ({UltimosCuatro(tarjetaBanco)}). Requiere revisión.";
        }
        return TextoFinanciero($"{pareja.Metodo}{(pareja.Validar ? " - validar" : "")}. Diferencia: {pareja.Diferencia:0.00}.");
    }

    internal static string TextoFinanciero(string value)
    {
        var text=value.Replace("el snapshot interno del corte",
            "las ventas de BellConnect consideradas en esta comparación",StringComparison.Ordinal);
        var match=Regex.Match(text,@"^([A-Z_]+)( - validar)?\. Diferencia: (-?\d+[.,]\d+)\.$",RegexOptions.CultureInvariant);
        if(!match.Success)return text;
        var description=match.Groups[1].Value switch
        {
            "EXACTA"=>"Coincidencia exacta",
            "AUTORIZACION_UNICA"=>"Pago localizado por número de autorización",
            "AUTORIZACION_MONTO"=>"Coinciden autorización y monto",
            "TARJETA_NO_COINCIDE"=>"La tarjeta no coincide",
            "MADRUGADA_SIN_TARJETA_POS"=>"Pago de madrugada localizado por autorización, importe, afiliación y hora. El POS no informó los últimos cuatro",
            "AUTORIZACION_MONTO_DIFIERE"=>"La autorización coincide, pero el monto difiere",
            "TB_FECHA_HORA_MONTO"=>"Coincidencia por tienda, fecha, hora y monto",
            "COBRO_POSTERIOR"=>"Cobro localizado en una liquidación posterior",
            "TB_FECHA_MONTO_HORA_APROX"=>"Coincidencia por tienda, fecha y monto con hora aproximada",
            _=>null,
        };
        if(description is null||!decimal.TryParse(match.Groups[3].Value.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var difference))return text;
        return description+(difference!=0?$" (diferencia: {match.Groups[3].Value})":"")+
            (match.Groups[2].Success?"; requiere revisión":"")+".";
    }
    // Hipotesis de seguimiento del MD 6.3, nunca cambia importes, parejas ni confirma fraude/reversos.
    internal static string Visa(ConciliacionPagoMotor payment,IEnumerable<ConciliacionExternoMotor> paid,string fallback)
    {
        static bool Empty(string? value)=>string.IsNullOrWhiteSpace(value)||value.Trim()=="-";
        static bool Card(string? value)=>value is{Length:4}&&value!="0000"&&value.All(char.IsDigit);
        if(Empty(payment.Autorizacion)&&Empty(payment.Referencia)&&payment.Monto%1m!=0)
            return "Venta registrada sin numero de autorizacion ni referencia: validar si realmente fue cobrada con tarjeta Visanet.";
        if(Empty(payment.Autorizacion))return fallback;
        var candidates=paid.Where(x=>x.FechaVenta.HasValue&&Math.Abs((x.FechaVenta.Value.Date-payment.FechaNegocio.Date).Days)<=1
            &&!Empty(x.Autorizacion)&&x.Autorizacion!=payment.Autorizacion).ToArray();
        if(Card(payment.Tarjeta)&&candidates.Any(x=>Card(x.Tarjeta)&&x.Tarjeta==payment.Tarjeta))
            return "Posible duplicado: misma tarjeta y monto pagados con otra autorizacion. Validar si fue reverso o anulacion; no es una conclusion automatica.";
        var later=candidates.Where(x=>Card(x.Tarjeta)&&Card(payment.Tarjeta)&&x.Tarjeta!=payment.Tarjeta&&x.Operacion.HasValue&&payment.Operacion.HasValue)
            .Where(x=>x.Operacion>payment.Operacion&&x.Operacion<=payment.Operacion!.Value.AddMinutes(15)).OrderBy(x=>x.Operacion).FirstOrDefault();
        return later is null?fallback:$"Posible intento rechazado o anulado que quedo registrado. Existe cobro con otra tarjeta, autorizacion {later.Autorizacion}, hora {later.Operacion:HH:mm:ss}. Validar con la tienda.";
    }
}
