using Finanzas.Application.Conciliacion;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed record ConciliacionPagoMotor(long Id, int IdRestaurante, DateTime FechaNegocio,
    DateTime? Operacion, decimal Monto, string? Autorizacion, string? Tarjeta, bool Delivery, string? Referencia=null,
    string? Afiliacion=null, int? IdFacturaPago=null, DateTime? FechaOperacionOrigen=null);
// FechaVenta es el dia aplicado al cruce; FechaVentaOriginal y Operacion conservan la fecha/hora del adquirente.
internal sealed record ConciliacionExternoMotor(long Id, int IdArchivo, DateTime? FechaVenta, DateTime? Operacion,
    decimal? Monto, string? Autorizacion, string? Tarjeta, int? IdRestaurante, long? IdMapa,
    bool Compartido, string? Liquidacion, bool Advertencia, bool EsVenta = true,
    string? Afiliacion=null,string? Terminal=null,string? Referencia=null,bool DiaNegocioAmbiguo=false,
    DateTime? FechaVentaOriginal=null,long? IdFacturaPagoDiaNegocio=null);
internal sealed record ConciliacionParejaMotor(long IdPago, long IdExterno, string Metodo,
    decimal Diferencia, int? Segundos, bool Validar, bool TarjetaDiferente, bool TiendaDiferente);
internal sealed record ConciliacionCruceMotor(IReadOnlyList<ConciliacionParejaMotor> Parejas,
    IReadOnlySet<long> InternosAmbiguos, IReadOnlySet<long> ExternosAmbiguos,
    IReadOnlySet<long> InternosPosiblesDuplicados,IReadOnlySet<long> ExternosPosiblesDuplicados);

// Reglas de los MD de Finanzas. Indices por autorizacion/monto y tienda/fecha/monto;
// nunca compara cada venta con todas las liquidaciones. No modifica importes de origen.
internal static class ConciliacionMotor
{
    internal const decimal CredomaticDiferenciaMaxima = 1.00m;

    private sealed record Edge(ConciliacionPagoMotor P, ConciliacionExternoMotor X, int CardRank, long TimeRank,
        int? Seconds, int Candidates);

    internal static ConciliacionCruceMotor Cruzar(string provider, IReadOnlyList<ConciliacionPagoMotor> payments,
        IReadOnlyList<ConciliacionExternoMotor> external, CancellationToken ct = default, ConciliacionPreparacionOptions? rules = null,
        bool visaSoloAutorizacion=false, bool reglasFinanzas=false)
    {
        if (provider is not ("VISANET" or "CREDOMATIC")) throw new InvalidOperationException("Proveedor no soportado.");
        if(provider=="VISANET" && visaSoloAutorizacion && !reglasFinanzas) return CruzarPorAutorizacionVisa(payments,external,ct);
        rules ??= new();
        if (rules.VisaToleranciaDias is < 0 or > 7 || rules.VisaToleranciaMinutos is < 0 or > 120 ||
            rules.VisaCobroPosteriorMinutos < rules.VisaToleranciaMinutos || rules.VisaCobroPosteriorMinutos > 1440)
            throw new InvalidOperationException("Las tolerancias de conciliación Visa no son válidas.");
        string Autorizacion(string? valor) => provider == "CREDOMATIC" && valor?.Trim() == "-" ? "" : Clave(valor);
        var usedP = new HashSet<long>(); var usedX = new HashSet<long>();
        var ambiguousP = new HashSet<long>(); var ambiguousX = new HashSet<long>();
        if (!reglasFinanzas) ambiguousX.UnionWith(external.Where(x=>x.DiaNegocioAmbiguo).Select(x=>x.Id));
        var output = new List<ConciliacionParejaMotor>();
        var valid = external.Where(x => x.EsVenta && x.Monto.HasValue && x.FechaVenta.HasValue).ToArray();
        var pagosMadrugada = valid.Where(x => provider=="VISANET" && x.IdFacturaPagoDiaNegocio.HasValue &&
            x.FechaVentaOriginal.HasValue && x.FechaVentaOriginal.Value.Date!=x.FechaVenta!.Value.Date)
            .Select(x=>x.IdFacturaPagoDiaNegocio!.Value).ToHashSet();
        // Afiliación o autorización solas NO son identidad. No borrar ni consumir candidatos repetidos.
        // Una repetición de la identidad compuesta se conserva para revisión, incluso entre archivos distintos.
        var repeatedP=payments.Where(p=>Clave(p.Afiliacion)!=""&&Autorizacion(p.Autorizacion)!=""&&p.Operacion.HasValue)
            .GroupBy(p=>(p.IdRestaurante,p.FechaNegocio.Date,p.Operacion,p.Monto,Afiliacion:Clave(p.Afiliacion),
                Autorizacion:Autorizacion(p.Autorizacion),p.Tarjeta,Referencia:Clave(p.Referencia)))
            .Where(g=>g.Count()>1).SelectMany(g=>g.Select(p=>p.Id)).ToHashSet();
        var repeatedX=valid.Where(x=>Clave(x.Afiliacion)!=""&&Autorizacion(x.Autorizacion)!=""&&x.Operacion.HasValue)
            .GroupBy(x=>(Fecha:x.FechaVenta!.Value.Date,x.Operacion,x.Monto,Afiliacion:Clave(x.Afiliacion),
                Terminal:Clave(x.Terminal),Autorizacion:Autorizacion(x.Autorizacion),x.Tarjeta,Referencia:Clave(x.Referencia)))
            .Where(g=>g.Count()>1).SelectMany(g=>g.Select(x=>x.Id)).ToHashSet();
        ambiguousP.UnionWith(repeatedP);ambiguousX.UnionWith(repeatedX);
        var repeatedInternalKeys=payments.Where(p=>repeatedP.Contains(p.Id))
            .Select(p=>(Autorizacion(p.Autorizacion),p.FechaNegocio.Date,p.Monto)).ToHashSet();
        var repeatedExternalKeys=valid.Where(x=>repeatedX.Contains(x.Id))
            .Select(x=>(Autorizacion(x.Autorizacion),x.FechaVenta!.Value.Date,x.Monto!.Value)).ToHashSet();
        var repeatedInternalCards=payments.Where(p=>repeatedP.Contains(p.Id))
            .Select(p=>(Autorizacion(p.Autorizacion),p.FechaNegocio.Date,p.Monto,Tarjeta:ValidCard(p.Tarjeta)?p.Tarjeta:null)).ToHashSet();
        var repeatedExternalCards=valid.Where(x=>repeatedX.Contains(x.Id))
            .Select(x=>(Autorizacion(x.Autorizacion),x.FechaVenta!.Value.Date,x.Monto!.Value,Tarjeta:ValidCard(x.Tarjeta)?x.Tarjeta:null)).ToHashSet();
        foreach(var p in payments)
            if(repeatedExternalKeys.Contains((Autorizacion(p.Autorizacion),p.FechaNegocio.Date,p.Monto))&&
                (!ValidCard(p.Tarjeta)||repeatedExternalCards.Contains((Autorizacion(p.Autorizacion),p.FechaNegocio.Date,p.Monto,p.Tarjeta))||
                    repeatedExternalCards.Contains((Autorizacion(p.Autorizacion),p.FechaNegocio.Date,p.Monto,null))))ambiguousP.Add(p.Id);
        foreach(var x in valid)
            if(repeatedInternalKeys.Contains((Autorizacion(x.Autorizacion),x.FechaVenta!.Value.Date,x.Monto!.Value))&&
                (!ValidCard(x.Tarjeta)||repeatedInternalCards.Contains((Autorizacion(x.Autorizacion),x.FechaVenta!.Value.Date,x.Monto!.Value,x.Tarjeta))||
                    repeatedInternalCards.Contains((Autorizacion(x.Autorizacion),x.FechaVenta!.Value.Date,x.Monto!.Value,null))))ambiguousX.Add(x.Id);
        DateTime FechaIndice(ConciliacionExternoMotor x) =>
            (reglasFinanzas ? x.FechaVentaOriginal ?? x.FechaVenta : x.FechaVenta)!.Value.Date;
        var ventana = reglasFinanzas ? (provider == "VISANET" ? rules.VisaToleranciaDias : 2) : 0;
        var conAutorizacion = valid.Where(x => Autorizacion(x.Autorizacion).Length > 0).ToArray();
        var auth = conAutorizacion.ToLookup(x => (Autorizacion(x.Autorizacion), FechaIndice(x)));
        var authAmount = conAutorizacion.ToLookup(x => (Autorizacion(x.Autorizacion), FechaIndice(x), x.Monto!.Value));
        var pagosPorAutorizacionMonto = payments.ToLookup(p => (Autorizacion(p.Autorizacion), p.FechaNegocio.Date, p.Monto));
        var byStore = valid.Where(x => x.IdRestaurante.HasValue && !x.Compartido)
            .ToLookup(x => (x.IdRestaurante!.Value, FechaIndice(x), x.Monto!.Value));
        var shared = valid.Where(x => x.Compartido).ToLookup(x => (FechaIndice(x), x.Monto!.Value));
        for (var level = 1; level <= 4; level++)
        {
            if (provider == "VISANET" && level >= 3 && !rules.VisaCruceSinAutorizacionHabilitado) break;
            {
                var edges = new List<Edge>();
                foreach (var p in payments)
                {
                    ct.ThrowIfCancellationRequested();
                    if (usedP.Contains(p.Id) || ambiguousP.Contains(p.Id)) continue;
                    var clave = Autorizacion(p.Autorizacion);
                    var diaOperacion = reglasFinanzas ? (p.Operacion ?? p.FechaNegocio).Date : p.FechaNegocio.Date;
                    IEnumerable<ConciliacionExternoMotor> candidates;
                    if (provider == "VISANET" && level <= 2 || provider == "CREDOMATIC" && level == 1)
                        candidates = clave.Length == 0 ? [] : Enumerable.Range(-ventana, ventana * 2 + 1)
                            .SelectMany(d => authAmount[(clave, p.FechaNegocio.Date.AddDays(d), p.Monto)]);
                    else if (provider == "CREDOMATIC" && level == 2)
                        candidates = clave.Length == 0 ? [] : (reglasFinanzas ? Enumerable.Range(-1, 3).SelectMany(d => auth[(clave, diaOperacion.AddDays(d))]) : auth[(clave, diaOperacion)]);
                    else
                    {
                        if (provider == "VISANET" && clave.Length > 0) continue;
                        // Credomatic permite autorizacion no encontrada; no omitir la identidad de tienda.
                        candidates = byStore[(p.IdRestaurante, diaOperacion, p.Monto)];
                        if (p.Delivery) candidates = candidates.Concat(shared[(diaOperacion, p.Monto)]);
                    }
                    var rows = new List<Edge>();
                    foreach (var x in candidates)
                    {
                        if (usedX.Contains(x.Id) || ambiguousX.Contains(x.Id)) continue;
                        // Fecha de venta, nunca la fecha de carga o de depósito. También en cruces por autorización.
                        if (!reglasFinanzas && x.FechaVenta!.Value.Date != p.FechaNegocio.Date) continue;
                        if (reglasFinanzas && x.IdFacturaPagoDiaNegocio.HasValue && p.IdFacturaPago.HasValue &&
                            x.IdFacturaPagoDiaNegocio != p.IdFacturaPago) continue;
                        if ((provider == "CREDOMATIC" && !reglasFinanzas) && level == 1 && !x.Compartido && x.IdRestaurante.HasValue &&
                            x.IdRestaurante != p.IdRestaurante &&
                            (authAmount[(clave,FechaIndice(x),p.Monto)].Count() > 1 ||
                             pagosPorAutorizacionMonto[(clave,p.FechaNegocio.Date,p.Monto)].Count() > 1))
                            continue;
                        var sameCard = ValidCard(p.Tarjeta) && ValidCard(x.Tarjeta) && p.Tarjeta == x.Tarjeta;
                        var seconds = p.Operacion.HasValue && x.Operacion.HasValue
                            ? (int?)(x.Operacion.Value - p.Operacion.Value).TotalSeconds : null;
                        if(!reglasFinanzas && provider=="VISANET" && p.IdFacturaPago is int origen)
                        {
                            var traslado=x.FechaVentaOriginal.HasValue && x.FechaVentaOriginal.Value.Date!=x.FechaVenta!.Value.Date;
                            if(traslado && x.IdFacturaPagoDiaNegocio!=origen) continue;
                            if(!ValidCard(p.Tarjeta) && pagosMadrugada.Contains(origen))
                            {
                                if(!traslado || x.IdRestaurante!=p.IdRestaurante || x.Compartido ||
                                    Clave(p.Afiliacion)=="" || Clave(p.Afiliacion)!=Clave(x.Afiliacion) ||
                                    p.Operacion?.Date!=x.FechaVentaOriginal?.Date ||
                                    seconds is null || Math.Abs(seconds.Value)>rules.VisaToleranciaMinutos*60) continue;
                            }
                            if(traslado && ValidCard(p.Tarjeta) && !sameCard) continue;
                        }
                        if (provider == "VISANET" && level == 1 && !sameCard) continue;
                        if (provider == "CREDOMATIC" && level == 2 &&
                            (x.IdRestaurante != p.IdRestaurante || x.Compartido || x.Monto == p.Monto ||
                             Math.Abs(x.Monto!.Value - p.Monto) > CredomaticDiferenciaMaxima ||
                             seconds is null || Math.Abs(seconds.Value) > 3600)) continue;
                        if (level >= 3)
                        {
                            if (FechaIndice(x) != diaOperacion || seconds is null) continue;
                            if (level == 3 && Math.Abs(seconds.Value) > (provider == "VISANET" ? rules.VisaToleranciaMinutos * 60 : 1800)) continue;
                            if (level == 4 && (seconds.Value < 0 || seconds.Value > (provider == "VISANET" ? rules.VisaCobroPosteriorMinutos * 60 : 7200))) continue;
                        }
                        rows.Add(new(p, x, sameCard ? 0 : 1, seconds is null ? long.MaxValue : Math.Abs((long)seconds.Value), seconds, 0));
                        // Una clave masivamente repetida es ambigua; no generar millones de pares ni elegir por ID.
                        if (rows.Count > 2000) break;
                    }
                    if (rows.Count > 2000)
                    { ambiguousP.Add(p.Id); foreach (var row in rows) ambiguousX.Add(row.X.Id); continue; }
                    foreach (var row in rows) edges.Add(row with { Candidates = rows.Count });
                }
                var ordered = provider == "CREDOMATIC" && level >= 3
                    ? edges.OrderBy(e => e.TimeRank).ThenBy(e => e.CardRank).ThenBy(e => e.P.Operacion).ThenBy(e => e.X.Liquidacion, LiquidationComparer)
                    : edges.OrderBy(e => e.CardRank).ThenBy(e => e.TimeRank).ThenBy(e => e.P.Operacion).ThenBy(e => e.X.Liquidacion, LiquidationComparer);
                var desempateCredomatic = reglasFinanzas && provider == "CREDOMATIC";
                if (desempateCredomatic) ordered = ordered.ThenBy(e => e.P.Id).ThenBy(e => e.X.Id);
                var candidatosPorExterno=edges.GroupBy(e=>e.X.Id).ToDictionary(g=>g.Key,g=>g.Count());
                // Detectar empates financieros sin usar la posicion de lectura como desempate.
                var tiesP = edges.GroupBy(e => (e.P.Id, e.CardRank, e.TimeRank,
                        Liquidacion: provider == "VISANET" ? null : LiquidationKey(e.X.Liquidacion)))
                    .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
                var tiesX = edges.GroupBy(e => (e.X.Id, e.CardRank, e.TimeRank, e.P.Operacion))
                    .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
                foreach (var edge in ordered)
                {
                    if (usedP.Contains(edge.P.Id) || usedX.Contains(edge.X.Id)) continue;
                    if (!desempateCredomatic && (tiesP.Contains(edge) || tiesX.Contains(edge)))
                    { ambiguousP.Add(edge.P.Id); ambiguousX.Add(edge.X.Id); continue; }
                    // Un empate entre los mejores no autoriza elegir despues un candidato peor.
                    if(ambiguousP.Contains(edge.P.Id)||ambiguousX.Contains(edge.X.Id))continue;
                    usedP.Add(edge.P.Id); usedX.Add(edge.X.Id);
                    var method = provider == "VISANET"
                        ? level switch { 1 => "EXACTA", 2 => "TARJETA_NO_COINCIDE", 3 => "TB_FECHA_HORA_MONTO", _ => "COBRO_POSTERIOR" }
                        : level switch { 1 => "AUTORIZACION_MONTO", 2 => "AUTORIZACION_MONTO_DIFIERE", 3 => "TB_FECHA_HORA_MONTO", _ => "TB_FECHA_MONTO_HORA_APROX" };
                    var madrugadaSinTarjeta = !reglasFinanzas && provider=="VISANET" && !ValidCard(edge.P.Tarjeta) &&
                        edge.P.IdFacturaPago is int pagoOrigen && pagosMadrugada.Contains(pagoOrigen);
                    if(madrugadaSinTarjeta) method="MADRUGADA_SIN_TARJETA_POS";
                    // Credomatic: ausencia de tarjeta no equivale a dos tarjetas distintas.
                    var cardMismatch = provider == "VISANET"
                        ? !madrugadaSinTarjeta && (!ValidCard(edge.P.Tarjeta) || !ValidCard(edge.X.Tarjeta) || edge.P.Tarjeta != edge.X.Tarjeta)
                        : ValidCard(edge.P.Tarjeta) && ValidCard(edge.X.Tarjeta) && edge.P.Tarjeta != edge.X.Tarjeta;
                    var storeMismatch = edge.X.IdRestaurante.HasValue && edge.X.IdRestaurante != edge.P.IdRestaurante;
                    output.Add(new(edge.P.Id, edge.X.Id, method, edge.P.Monto - edge.X.Monto!.Value, edge.Seconds,
                        edge.X.Advertencia || edge.Candidates > 1 || candidatosPorExterno[edge.X.Id] > 1 || cardMismatch || storeMismatch || edge.P.Monto != edge.X.Monto,
                        cardMismatch, storeMismatch));
                }
            }
        }
        ambiguousP.ExceptWith(usedP); ambiguousX.ExceptWith(usedX);
        return new(output, ambiguousP, ambiguousX,repeatedP,repeatedX);
    }
    private static ConciliacionCruceMotor CruzarPorAutorizacionVisa(IReadOnlyList<ConciliacionPagoMotor> pagos,
        IReadOnlyList<ConciliacionExternoMotor> externos,CancellationToken ct)
    {
        var internos=pagos.ToLookup(p=>(Fecha:(p.FechaOperacionOrigen??p.Operacion??p.FechaNegocio).Date,Autorizacion:Clave(p.Autorizacion)));
        var movimientos=externos.Where(x=>x.EsVenta && x.Monto.HasValue && x.FechaVenta.HasValue)
            .ToLookup(x=>(Fecha:(x.FechaVentaOriginal??x.FechaVenta)!.Value.Date,Autorizacion:Clave(x.Autorizacion)));
        var parejas=new List<ConciliacionParejaMotor>();
        var ambiguosPOS=new HashSet<long>();
        var ambiguosBanco=new HashSet<long>();
        foreach(var grupo in movimientos)
        {
            ct.ThrowIfCancellationRequested();
            if(grupo.Key.Autorizacion.Length==0) continue;
            var candidatos=internos[grupo.Key].ToArray();
            var filas=grupo.ToArray();
            var repetida = filas.Length > 1 || candidatos.Length > 1;
            var porPago = candidatos.ToLookup(p => (long?)p.IdFacturaPago);
            var porOrigen = filas.ToLookup(x => x.IdFacturaPagoDiaNegocio);
            if (repetida) ambiguosPOS.UnionWith(candidatos.Select(p => p.Id));
            foreach (var x in filas)
            {
                if (repetida || x.DiaNegocioAmbiguo) ambiguosBanco.Add(x.Id);
                if (x.DiaNegocioAmbiguo)
                {
                    if (!repetida) ambiguosPOS.UnionWith(candidatos.Select(p => p.Id));
                    continue;
                }
                if (x.IdFacturaPagoDiaNegocio is not long origen || porOrigen[origen].Count() != 1) continue;
                var pos = porPago[origen];
                if (pos.Count() != 1) continue;
                var p = pos.First();
                if (p.FechaNegocio.Date != x.FechaVenta!.Value.Date) continue;
                var afiliacionBanco = Clave(x.Afiliacion);
                var afiliacionPos = Clave(p.Afiliacion);
                if (repetida && (x.Monto != p.Monto || x.Compartido || x.IdRestaurante != p.IdRestaurante ||
                    afiliacionBanco.Length == 0 || (afiliacionPos.Length > 0 && afiliacionPos != afiliacionBanco))) continue;
                var tarjetaPos = ValidCard(p.Tarjeta);
                var tarjetaBanco = ValidCard(x.Tarjeta);
                var tarjetasDiferentes = tarjetaPos && tarjetaBanco && p.Tarjeta != x.Tarjeta;
                var revisarTarjeta = tarjetasDiferentes || tarjetaPos != tarjetaBanco || (repetida && !tarjetaPos);
                var fechaCompatible = Math.Abs((grupo.Key.Fecha - p.FechaNegocio.Date).Days) <= 1;
                if (repetida && revisarTarjeta && !fechaCompatible) continue;
                ambiguosPOS.Remove(p.Id);
                ambiguosBanco.Remove(x.Id);
                var diferencia=p.Monto-x.Monto!.Value;
                var tienda=x.IdRestaurante.HasValue && x.IdRestaurante!=p.IdRestaurante;
                int? segundos=p.Operacion.HasValue && x.Operacion.HasValue ? (int)(x.Operacion.Value-p.Operacion.Value).TotalSeconds : null;
                var nivelDos = revisarTarjeta && diferencia == 0 && fechaCompatible;
                var metodo = nivelDos ? "TARJETA_NO_COINCIDE" : repetida ? "AUTORIZACION_MONTO"
                    : diferencia == 0 ? "AUTORIZACION_UNICA" : "AUTORIZACION_MONTO_DIFIERE";
                parejas.Add(new(p.Id,x.Id,metodo,diferencia,segundos,
                    diferencia!=0 || nivelDos || tarjetasDiferentes || tienda || x.Advertencia,nivelDos || tarjetasDiferentes,tienda));
            }
        }
        return new(parejas,ambiguosPOS,ambiguosBanco,new HashSet<long>(),new HashSet<long>());
    }

    private static string Clave(string? value)
    {
        var key=value?.Trim().ToUpperInvariant()??"";
        return key.All(char.IsDigit)?key.TrimStart('0'):key;
    }
    private static bool ValidCard(string? value) => value is { Length: 4 } && value != "0000" && value.All(char.IsDigit);
    private static string? LiquidationKey(string? value)=>System.Numerics.BigInteger.TryParse(value,out var number)?number.ToString():value;
    private static readonly IComparer<string?> LiquidationComparer=Comparer<string?>.Create((a,b)=>
        a is null?b is null?0:1:b is null?-1:
        System.Numerics.BigInteger.TryParse(a,out var na)&&System.Numerics.BigInteger.TryParse(b,out var nb)?na.CompareTo(nb):StringComparer.Ordinal.Compare(a,b));
}
