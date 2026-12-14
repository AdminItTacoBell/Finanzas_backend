using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    private sealed record ConciliacionTrabajo(int Id, int IdPais, string Proveedor, int IdUsuario,
        string AlcanceTiendasJson, string Proceso, int Intento);

    private sealed record Raw(ConciliacionExternoMotor X, string? Comercio, string? Nombre, string? Afiliacion, string? Terminal, string? Lote,bool Invalido=false);
    private sealed record Catalog(int Id, int Codigo, string? Visa, string? Credo, string? TerminalVisa, string? TerminalCredo);
    private sealed record Map(long Id, int Archivo, string? Afiliacion, string? Codigo);
    private sealed class ContratoLecturaException(string mensaje) : Exception(mensaje);
    private sealed record Entrada(DateTime Desde, DateTime Hasta, bool Nacional, string Parametros, HashSet<DateTime> Documentos,
        List<ConciliacionPagoMotor> Pagos, List<Raw> Externos, List<Map> Mapas, List<Catalog> Catalogos, List<(string Afiliacion,int Tienda)> AfiliacionesPos,
        IReadOnlySet<string> ComerciosCompartidos);
    // Respaldo mientras no se instale el catálogo: códigos DELIVERY conocidos en el MD Credomatic 3.3.
    private static readonly string[] CompartidosConocidosCredomatic = ["10624711", "10644321"];

    public async Task<bool> CruzarSiguienteCorteAsync(CancellationToken stoppingToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        budget.CancelAfter(TimeSpan.FromMinutes(10)); // Menor que lease de 15 minutos, incluso con SQL.
        var ct = budget.Token; var process = Guid.NewGuid().ToString("N");
        await using var conexion = (SqlConnection)_conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        ConciliacionTrabajo? job;
        await using (var command = await ComandoMotorAsync(conexion, null, "TOMAR", null, process, ct))
        {
            command.Parameters.AddWithValue("@Reglas", JsonSerializer.Serialize(new { version = "DIA_NEGOCIO_20261118",
                iva = _reglas.TasaIva, retencion = _reglas.TasaRetencion, visaSoloAutorizacion=true,
                perfilCruce = "MD_FINANZAS_20261130", visaDias = _reglas.VisaToleranciaDias, fechaCruce="DIA_NEGOCIO_FACTURA_POR_IDENTIDAD_UNICA", alcance="SOLO_DIA_NEGOCIO", duplicados="IDENTIDAD_COMPUESTA_REVISION_SIN_ELIMINAR", visaMinutos = _reglas.VisaToleranciaMinutos,
                visaSinAutorizacion = _reglas.VisaCruceSinAutorizacionHabilitado, cobroPosteriorMinutos = _reglas.VisaCobroPosteriorMinutos,
                credomaticDias = 2, montoDifiereMinutos = 60, montoDifiereMaximo = ConciliacionMotor.CredomaticDiferenciaMaxima, credomaticMinutos = 30,
                cobertura = "MD_VISA_ULTIMA_VENTA_GLOBAL_CREDOMATIC_DOCUMENTOS", diasTransitoCredomatic=Math.Max(1,_reglas.CredomaticDiasTransito),
                visaCobroPosteriorTodas = true,
                observacionIntentoVisaMinutos=15, correccionPos = false }, Json));
            await using var r = await command.ExecuteReaderAsync(ct);
            job = await r.ReadAsync(ct) ? new(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetInt32(3), r.GetString(4), process, r.GetInt32(5)) : null;
            while (await r.NextResultAsync(ct)) { }
        }
        if (job is null) return false;
        var etapa = "validación de permisos";
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var allowed = (await ObtenerAlcanceTrabajoAsync(job.IdUsuario, job.IdPais, job.AlcanceTiendasJson, true, ct)).Permitidos;
            var inicioLectura = reloj.ElapsedMilliseconds;
            etapa = "lectura de ventas y movimientos";
            var input = await ReadAsync(conexion, job, allowed, ct);
            var inicioCruce = reloj.ElapsedMilliseconds;
            etapa = "emparejamiento";
            var resolved = Resolve(job.Proveedor, input, permitirNombre:job.Proveedor!="CREDOMATIC");
            ConciliacionCruceMotor Cruzar(List<Raw> filas) => ConciliacionMotor.Cruzar(job.Proveedor, input.Pagos,
                filas.Where(r => r.X.FechaVenta >= input.Desde && r.X.FechaVenta <= input.Hasta)
                    .Select(r => r.X).ToArray(), ct, _reglas, reglasFinanzas: true);
            var result = Cruzar(resolved);
            // Inferencia solo desde parejas fuertes de comercio NO compartido, sin contradiccion ni empate.
            if (job.Proveedor == "CREDOMATIC" && resolved.Any(x => x.X.IdRestaurante is null && !x.X.Compartido))
            {
                var byExternal = resolved.ToDictionary(x => x.X.Id); var byPayment = input.Pagos.ToDictionary(p => p.Id);
                var inferred = result.Parejas.Where(p => p.Metodo == "AUTORIZACION_MONTO" && !p.Validar)
                    .Select(p => (Raw: byExternal[p.IdExterno], Store: byPayment[p.IdPago].IdRestaurante))
                    .Where(p => !p.Raw.X.Compartido && p.Raw.Comercio is not null).GroupBy(p => p.Raw.Comercio!)
                    .Select(g => new { Code = g.Key, Stores = g.GroupBy(v => v.Store).OrderByDescending(s => s.Count()).ToArray() })
                    .Where(g => g.Stores.Length == 1 || g.Stores[0].Count() > g.Stores[1].Count())
                    .ToDictionary(g => g.Code, g => g.Stores[0].Key);
                var enriched = resolved.Select(x => x.X.IdRestaurante is null && !x.X.Compartido
                    ? x.Comercio is not null && inferred.TryGetValue(x.Comercio, out var store)
                        ? x with { X = x.X with { IdRestaurante = store, Advertencia = true } }
                        : ResolveNombre(x,input)
                    : x).ToList();
                if (!resolved.SequenceEqual(enriched))
                {
                    resolved = enriched;
                    result = Cruzar(resolved);
                }
            }
            var inicioPublicacion = reloj.ElapsedMilliseconds;
            etapa = "publicación de resultados";
            await PublishAsync(conexion, job, allowed, input, resolved, result, ct);
            _logger.LogInformation("Cruce {IdConciliacion} {Proveedor} publicado. Internos {Pagos}, externos {Externos}, lectura {LecturaMs} ms, emparejamiento {CruceMs} ms, publicación {PublicacionMs} ms.",
                job.Id, job.Proveedor, input.Pagos.Count, resolved.Count, inicioCruce-inicioLectura, inicioPublicacion-inicioCruce, reloj.ElapsedMilliseconds-inicioPublicacion);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            var sql = exception as SqlException;
            // Registrar el punto de fallo sin exponer valores de ventas, tarjetas o parámetros SQL.
            _logger.LogWarning("Cruce {IdConciliacion} {Proveedor}, intento {Intento}, etapa {Etapa}, transcurrido {Ms} ms, error {Tipo}, SQL {CodigoSql}, procedimiento {Procedimiento}, línea {Linea}. {Diagnostico} {Traza}",
                job.Id, job.Proveedor, job.Intento, etapa, reloj.ElapsedMilliseconds, exception.GetType().Name, sql?.Number, sql?.Procedure, sql?.LineNumber,
                (exception as ContratoLecturaException)?.Message, exception.StackTrace);
            // Usar token de host: el presupuesto puede expirar y todavia permite registrar el reintento.
            await using var fail = await ComandoMotorAsync(conexion, null, "FALLAR", job.Id, process, stoppingToken);
            fail.Parameters.AddWithValue("@Mensaje", exception is ContratoLecturaException contrato ? contrato.Message : exception is UnauthorizedAccessException
                ? "Se requiere permiso de conciliar y el alcance completo del corte."
                : sql?.Number == -2 ? $"Se agotó el tiempo de espera SQL durante la {etapa}."
                : "El cruce fallo; se reintentara hasta tres veces sin publicar resultados parciales.");
            await fail.ExecuteNonQueryAsync(stoppingToken);
        }
        return true;
    }

    private async Task<SqlCommand> ComandoMotorAsync(SqlConnection conexion, SqlTransaction? tx, string accion,
        int? id, string proceso, CancellationToken ct)
    {
        var referencias = await ObtenerReferenciasAsync(ct);
        var comando = conexion.CreateCommand();
        comando.Transaction = tx;
        comando.CommandText = "finanzas.ConciliacionVentasMotor";
        comando.CommandType = CommandType.StoredProcedure;
        comando.CommandTimeout = 90;
        comando.Parameters.AddWithValue("@Accion", accion);
        comando.Parameters.AddWithValue("@IdConciliacion", (object?)id ?? DBNull.Value);
        comando.Parameters.AddWithValue("@Proceso", proceso);
        comando.Parameters.Add(new SqlParameter("@ReferenciasConciliacionJson", SqlDbType.NVarChar, -1) { Value = referencias });
        return comando;
    }

    private static bool UsaAutorizacionVisa(string proveedor,string parametros)
    {
        if(proveedor!="VISANET") return false;
        using var doc=JsonDocument.Parse(parametros);
        return doc.RootElement.TryGetProperty("reglasMotor",out var reglas) &&
            reglas.TryGetProperty("visaSoloAutorizacion",out var activa) && activa.ValueKind==JsonValueKind.True;
    }
    private async Task<Entrada> ReadAsync(SqlConnection conexion, ConciliacionTrabajo job, int[] allowed, CancellationToken ct)
    {
        await using var cmd = await ComandoMotorAsync(conexion, null, "LEER", job.Id, job.Proceso, ct);
        cmd.Parameters.AddWithValue("@Permitidos", JsonSerializer.Serialize(allowed));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Trabajo no disponible.");
        var from = r.GetDateTime(0); var to = r.GetDateTime(1); var national = r.GetBoolean(2); var parameters = r.GetString(3);
        using var docs = JsonDocument.Parse(r.GetString(4));
        var dates = docs.RootElement.EnumerateArray().Select(d => d.GetProperty("fechaDocumento").GetDateTime().Date).ToHashSet();
        await r.NextResultAsync(ct); var payments = new List<ConciliacionPagoMotor>();
        if(UsaAutorizacionVisa(job.Proveedor,parameters) && r.FieldCount<12)
            throw new ContratoLecturaException($"Lectura de pagos Visanet incompleta ({r.FieldCount} columnas). Se requiere el paquete SQL de autorización única Visanet.");
        var posAffiliations=new List<(string Afiliacion,int Tienda)>();
        while (await r.ReadAsync(ct))
        {
            payments.Add(new(r.GetInt64(0), r.GetInt32(1), r.GetDateTime(2), Date(r, 3), r.GetDecimal(4), Text(r, 5), Text(r, 6), r.GetBoolean(7),Text(r,9),Text(r,8),
                r.FieldCount>10?r.GetInt32(10):null,r.FieldCount>11?Date(r,11):null));
            if(Text(r,8) is {Length:>0} affiliation)posAffiliations.Add((affiliation,r.GetInt32(1)));
        }
        await r.NextResultAsync(ct); var external = new List<Raw>();
        var referencesIncluded=r.FieldCount>=19;
        while (await r.ReadAsync(ct))
        {
            if(r.FieldCount<18)throw new ContratoLecturaException($"Lectura de movimientos incompleta ({r.FieldCount} columnas). Se requiere el paquete SQL de día de negocio.");
            var core = new ConciliacionExternoMotor(r.GetInt64(0), r.GetInt32(1), Date(r, 2), Date(r, 3), r.IsDBNull(4) ? null : r.GetDecimal(4),
                Text(r, 5), Text(r, 6), null, null, false, Text(r, 11), r.GetInt32(14) != 2200,
                r.GetInt32(14)!=2202&&(job.Proveedor != "CREDOMATIC" || Text(r, 13) == "0"),Text(r,9)??Text(r,7),Text(r,10),
                Referencia:referencesIncluded?Text(r,18):null,
                DiaNegocioAmbiguo:r.GetInt32(17)>1,FechaVentaOriginal:Date(r,15),IdFacturaPagoDiaNegocio:r.IsDBNull(16)?null:r.GetInt64(16));
            external.Add(new(core, Text(r, 7), Text(r, 8), Text(r, 9), Text(r, 10), Text(r, 12),r.GetInt32(14)==2202));
        }
        await r.NextResultAsync(ct); var maps = new List<Map>();
        while (await r.ReadAsync(ct)) maps.Add(new(r.GetInt64(0), r.GetInt32(1), Text(r, 2), Text(r, 3)));
        await r.NextResultAsync(ct); var catalogs = new List<Catalog>();
        while (await r.ReadAsync(ct)) catalogs.Add(new(r.GetInt32(0), r.GetInt32(1), Text(r, 2), Text(r, 3), Text(r, 4), Text(r, 5)));
        while (await r.NextResultAsync(ct)) { }
        await r.CloseAsync();
        // Compatibilidad con el paquete anterior; el motor optimizado trae la referencia en la misma lectura.
        if(!referencesIncluded)
        {
            var references=await LeerReferenciasExternasAsync(conexion, job.Id, ct);
            external=external.Select(raw=>raw with{X=raw.X with{Referencia=references.GetValueOrDefault(raw.X.Id)}}).ToList();
        }
        var compartidos = await LeerComerciosCompartidosAsync(conexion, job.Proveedor, ct);
        return new(from, to, national, parameters, dates, payments, external, maps, catalogs,posAffiliations,compartidos);
    }
    private sealed record ComercioCompartido(string Codigo);
    // MD Credomatic 3.3: los comercios compartidos (DELIVERY) se administran en catálogo, no en código.
    private async Task<HashSet<string>> LeerComerciosCompartidosAsync(SqlConnection conexion, string proveedor, CancellationToken ct)
    {
        try
        {
            var codigos = await conexion.QueryAsync<ComercioCompartido>(new CommandDefinition("""
                SELECT codigoComercio AS Codigo FROM finanzas.ConciliacionComercioCompartido
                WHERE proveedor=@Proveedor AND estado=1
                """, new { Proveedor = proveedor }, cancellationToken: ct));
            return codigos.Select(c => Key(c.Codigo)).Where(c => c.Length > 0).ToHashSet();
        }
        catch (SqlException e) when (e.Number == 208)
        {
            _logger.LogWarning("Falta el catálogo finanzas.ConciliacionComercioCompartido; se usan los comercios DELIVERY conocidos.");
            return proveedor == "CREDOMATIC" ? CompartidosConocidosCredomatic.ToHashSet() : [];
        }
    }
    private sealed record ReferenciaExterna(long Id,string? Referencia);
    private static async Task<Dictionary<long,string?>> LeerReferenciasExternasAsync(SqlConnection conexion, int id, CancellationToken ct)
        => (await conexion.QueryAsync<ReferenciaExterna>(new CommandDefinition("""
            SELECT x.idConciliacionVentaMovimientoExterno Id,
              COALESCE(NULLIF(LTRIM(RTRIM(x.referenciaOriginal)),''),NULLIF(LTRIM(RTRIM(x.numeroDocumento)),'')) Referencia
            FROM finanzas.ConciliacionVentaArchivoVinculo v
            JOIN finanzas.ConciliacionVentaMovimientoExterno x ON x.idConciliacionVentaArchivo=v.idConciliacionVentaArchivo AND x.estado=1
            WHERE v.idConciliacionVenta=@IdConciliacion AND v.estado=1
            """, new { IdConciliacion = id }, cancellationToken: ct))).ToDictionary(x => x.Id, x => x.Referencia);
    private static DateTime? Date(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDateTime(i);
    private static string? Text(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i).Trim();
    private static string Key(string? value)
    {
        var key = value?.Trim().ToUpperInvariant() ?? "";
        return key.Length > 0 && key.All(char.IsDigit) ? key.TrimStart('0') : key;
    }

    private static Raw ResolveNombre(Raw raw,Entrada input)
    {
        if(raw.X.Compartido||raw.X.IdRestaurante.HasValue||raw.Nombre is null)return raw;
        var match=Regex.Match(raw.Nombre,@"\bTB0*(\d{1,3})\b",RegexOptions.IgnoreCase);
        if(!match.Success||!int.TryParse(match.Groups[1].Value,out var code))return raw;
        var candidates=input.Catalogos.Where(c=>c.Codigo==code).Select(c=>c.Id).Distinct().ToArray();
        return candidates.Length==1?raw with{X=raw.X with{IdRestaurante=candidates[0]}}:raw;
    }

    private static List<Raw> Resolve(string provider, Entrada input,bool permitirNombre=true)
    {
        var storesByCode = input.Catalogos.DistinctBy(c => c.Id).ToLookup(c => c.Codigo);
        var aliases = input.Catalogos.SelectMany(c => new[] { provider == "VISANET" ? c.Visa : c.Credo,
                provider == "VISANET" ? c.TerminalVisa : c.TerminalCredo }.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => (Key: Key(a), c.Id)))
            .ToLookup(c => c.Key, c => c.Id);
        var maps = input.Mapas.ToLookup(m => (m.Archivo, Key(m.Afiliacion)));
        var posAliases=input.AfiliacionesPos.ToLookup(p=>Key(p.Afiliacion),p=>p.Tienda);
        return input.Externos.Select(raw =>
        {
            var shared = provider == "CREDOMATIC" && (input.ComerciosCompartidos.Contains(Key(raw.Comercio)) ||
                raw.Nombre?.StartsWith("TACO BELL DELIVERY", StringComparison.OrdinalIgnoreCase) == true);
            if (shared) return raw with { X = raw.X with { Compartido = true } };
            long? mapId = null; var candidates = new HashSet<int>();
            if (provider == "VISANET") foreach (var map in maps[(raw.X.IdArchivo, Key(raw.Afiliacion))])
            {
                if (int.TryParse(map.Codigo?.Replace("TB", "", StringComparison.OrdinalIgnoreCase), out var code))
                    foreach (var store in storesByCode[code]) { candidates.Add(store.Id); mapId ??= map.Id; }
            }
            if (candidates.Count == 0)
            {
                if(provider=="VISANET")foreach(var store in posAliases[Key(raw.Afiliacion)])candidates.Add(store);
                if(candidates.Count==0)foreach (var id in aliases[Key(provider == "VISANET" ? raw.Afiliacion : raw.Comercio)]) candidates.Add(id);
                if (provider == "CREDOMATIC") foreach (var id in aliases[Key(raw.Terminal)]) candidates.Add(id);
            }
            if (provider == "CREDOMATIC" && permitirNombre && candidates.Count == 0 && raw.Nombre is not null)
            {
                var match = Regex.Match(raw.Nombre, @"\bTB0*(\d{1,3})\b", RegexOptions.IgnoreCase);
                if (match.Success && int.TryParse(match.Groups[1].Value, out var code)) foreach (var store in storesByCode[code]) candidates.Add(store.Id);
            }
            return raw with { X = raw.X with { IdRestaurante = candidates.Count == 1 ? candidates.Single() : null,
                IdMapa = candidates.Count == 1 ? mapId : null, Advertencia = raw.X.Advertencia || candidates.Count > 1 } };
        }).ToList();
    }

    private static readonly (string Name, Type Type)[] ResultColumns = [
        ("idConciliacionVentaPagoInterno",typeof(long)),("idConciliacionVentaArchivo",typeof(int)),("idConciliacionVentaMovimientoExterno",typeof(long)),
        ("idMovimientoAfiliacion",typeof(long)),("idRestauranteAfiliacion",typeof(int)),("idRestauranteAplicado",typeof(int)),
        ("origenAsignacionTienda",typeof(string)),("idEstadoCoincidencia",typeof(int)),("idEstadoPago",typeof(int)),
        ("clasificacionTemporal",typeof(string)),("esComercioCompartido",typeof(bool)),("metodoCruce",typeof(string)),
        ("montoDiferencia",typeof(decimal)),("diferenciaSegundos",typeof(int)),("tieneDiferenciaTarjeta",typeof(bool)),
        ("tieneDiferenciaRestaurante",typeof(bool)),("requiereValidacion",typeof(bool)),("observacion",typeof(string)),("evidenciaCruceJson",typeof(string))];

    private async Task PublishAsync(SqlConnection conexion, ConciliacionTrabajo job, int[] allowed, Entrada input, List<Raw> external,
        ConciliacionCruceMotor result, CancellationToken ct)
    {
        var byX = external.ToDictionary(x => x.X.Id); var pairs = result.Parejas.ToDictionary(p => p.IdPago);
        var paresPorMovimiento = result.Parejas.ToDictionary(p => p.IdExterno); var scope = JsonSerializer.Deserialize<int[]>(job.AlcanceTiendasJson)!.ToHashSet();
        var storeCodes = input.Catalogos.DistinctBy(c => c.Id).ToDictionary(c => c.Id, c => c.Codigo);
        var coverage = input.Pagos.Select(p => (p.IdRestaurante, Day: p.FechaNegocio.Date)).ToHashSet();
        var internalById=input.Pagos.ToDictionary(p=>p.Id);
        var cobertura = new ConciliacionCobertura(job.Proveedor, input.Documentos, _reglas.CredomaticDiasTransito);
        foreach (var raw in external) cobertura.Registrar(raw.X);
        var paidByStoreAmount=result.Parejas.Select(pair=>(Payment:internalById[pair.IdPago],External:byX[pair.IdExterno].X))
            .ToLookup(pair=>(pair.Payment.IdRestaurante,pair.External.Monto));
        IEnumerable<object?[]> Rows()
        {
            foreach (var p in input.Pagos)
            {
                ct.ThrowIfCancellationRequested();
                pairs.TryGetValue(p.Id, out var pair); var raw = pair is null ? null : byX[pair.IdExterno]; var x = raw?.X;
                var ambiguous = result.InternosAmbiguos.Contains(p.Id);
                var expected = p.FechaNegocio.Date.AddDays(1);
                var limite = cobertura.UltimaVentaCubierta;
                var limiteDocumental = cobertura.FechaDocumentoLimite(p.FechaNegocio);
                var covered = cobertura.Cubre(p.FechaNegocio, p.Operacion);
                var state = pair is not null ? 2400 : covered ? 2401 : 2402;
                var observation = pair is not null ? ConciliacionObservaciones.Pareja(pair, p.Tarjeta, x?.Tarjeta)
                    : result.InternosPosiblesDuplicados.Contains(p.Id) ? "Posible duplicado interno: se repiten tienda, afiliacion, fecha/hora, autorizacion y monto. Se conservaron los movimientos sin confirmar una pareja; revisar referencia y tarjeta."
                    : ambiguous ? "Hay varios candidatos equivalentes; no se confirmo una pareja por orden de archivo."
                    : !covered ? job.Proveedor == "VISANET"
                        ? limite is null ? "En espera de liquidación: todavía no se recibió ninguna liquidación Visanet con ventas."
                            : $"En espera de liquidación. Última venta cubierta por las liquidaciones recibidas: {limite:dd/MM/yyyy HH:mm:ss}."
                        : $"En tránsito: falta recibir la liquidación del {expected:dd/MM/yyyy}" +
                          (cobertura.DiasTransito > 1 ? $" al {limiteDocumental:dd/MM/yyyy}" : "") + "; no se presume un pago faltante."
                    : string.IsNullOrEmpty(p.Autorizacion) ? "Sin autorizacion y sin cobro equivalente; verificar el medio de pago con la tienda."
                    : "Autorizacion no encontrada en los documentos recibidos; requiere seguimiento con el adquirente.";
                if(job.Proveedor=="VISANET"&&pair is null&&!ambiguous&&covered)
                    observation=ConciliacionObservaciones.Visa(p,paidByStoreAmount[(p.IdRestaurante,(decimal?)p.Monto)].Select(v=>v.External),observation);
                var evidence = JsonSerializer.Serialize(new { codigoTienda = storeCodes.GetValueOrDefault(p.IdRestaurante),
                    tarjetaInterna = p.Tarjeta, tarjetaExterna = x?.Tarjeta, fechaDocumentoEsperada = expected,
                    fechaDocumentoLimite=job.Proveedor=="CREDOMATIC"?limiteDocumental:(DateTime?)null,
                    ultimaVentaCubiertaVisa=limite,
                    versionCobertura="DOCUMENTO_2",documentoRecibido = covered,
                    diaNegocioAsignado=p.FechaNegocio,fechaVentaOriginal=x?.FechaVentaOriginal,
                    idFacturaPagoDiaNegocio=x?.IdFacturaPagoDiaNegocio,version = "DIA_NEGOCIO_20261118" }, Json);
                yield return [p.Id,x?.IdArchivo,x?.Id,x?.IdMapa,x?.IdRestaurante,p.IdRestaurante,"VENTA_CRUZADA",
                    pair is null ? ambiguous ? 2303 : 2302 : pair.Validar ? 2301 : 2300,state,
                    p.FechaNegocio < input.Desde ? "ANTERIOR_AL_PERIODO" : "DENTRO_DEL_PERIODO",x?.Compartido ?? false,
                    pair?.Metodo,pair?.Diferencia,pair?.Segundos,pair?.TarjetaDiferente ?? false,pair?.TiendaDiferente ?? false,
                    pair is null || pair.Validar,observation,evidence];
            }
            foreach (var raw in external.Where(x => !paresPorMovimiento.ContainsKey(x.X.Id)))
            {
                ct.ThrowIfCancellationRequested(); var x = raw.X;
                if (x.IdRestaurante is not null && !scope.Contains(x.IdRestaurante.Value) || x.IdRestaurante is null && !input.Nacional) continue;
                var temporal = x.FechaVenta < input.Desde ? "ANTERIOR_AL_PERIODO" : x.FechaVenta > input.Hasta ? "POSTERIOR_AL_PERIODO" : "DENTRO_DEL_PERIODO";
                var hasInternal = input.Pagos.Count > 0 && temporal == "DENTRO_DEL_PERIODO" && x.IdRestaurante.HasValue && x.FechaVenta.HasValue &&
                    coverage.Contains((x.IdRestaurante.Value,x.FechaVenta.Value.Date));
                var ambiguous = result.ExternosAmbiguos.Contains(x.Id);
                var observation = raw.Invalido ? "Registro externo invalido; no se usa para confirmar un pago. Revisar el original."
                    : !x.EsVenta ? "Tipo de operacion distinto de venta; no se empareja automaticamente."
                    : result.ExternosPosiblesDuplicados.Contains(x.Id) ? "Posible duplicado del adquirente: se repiten afiliacion/terminal, fecha/hora, autorizacion y monto. No se elimino ni se confirmo una pareja; requiere revision."
                    : temporal == "ANTERIOR_AL_PERIODO" ? $"Venta del {x.FechaVenta:dd/MM/yyyy}, anterior al periodo; importe bancario incluido en saldo anterior."
                    : !hasInternal ? "Sin cobertura interna suficiente para concluir ausencia de registro; revisar datos del periodo y tienda."
                    : ambiguous ? "Movimiento con candidatos ambiguos; requiere revision."
                    : "Pagada por el adquirente, no localizada en las ventas de BellConnect consideradas en esta comparación.";
                yield return [null,x.IdArchivo,x.Id,x.IdMapa,x.IdRestaurante,x.IdRestaurante,
                    x.Compartido ? "COMPARTIDO" : x.IdMapa.HasValue ? "MAPA_ARCHIVO" : x.IdRestaurante.HasValue ? "CATALOGO_EXISTENTE" : "SIN_ASIGNAR",
                    !x.EsVenta ? 2304 : ambiguous ? 2303 : !hasInternal ? 2304 : 2302,2403,temporal,x.Compartido,null,null,null,false,false,true,observation,
                    JsonSerializer.Serialize(new { codigoTienda = x.IdRestaurante.HasValue ? (int?)storeCodes.GetValueOrDefault(x.IdRestaurante.Value) : null,
                        tieneCoberturaInterna = hasInternal, comercio = raw.Comercio,
                        diaNegocioAsignado=x.FechaVenta,fechaVentaOriginal=x.FechaVentaOriginal,
                        idFacturaPagoDiaNegocio=x.IdFacturaPagoDiaNegocio,diaNegocioAmbiguo=x.DiaNegocioAmbiguo,
                        version = "DIA_NEGOCIO_20261118" },Json)];
            }
        }
        await using var tx = (SqlTransaction)await conexion.BeginTransactionAsync(ct);
        await using (var create = conexion.CreateCommand())
        {
            create.Transaction = tx;
            create.CommandText = $"SELECT TOP(0) {string.Join(',',ResultColumns.Select(c => c.Name))} INTO #ResultadosCruce FROM finanzas.ConciliacionVentaResultado;";
            await create.ExecuteNonQueryAsync(ct);
        }
        using var table = new DataTable(); foreach (var column in ResultColumns) table.Columns.Add(column.Name,column.Type);
        using var bulk = new SqlBulkCopy(conexion,SqlBulkCopyOptions.CheckConstraints,tx)
            { DestinationTableName = "#ResultadosCruce",BatchSize=1000,BulkCopyTimeout=90 };
        foreach (var column in ResultColumns) bulk.ColumnMappings.Add(column.Name,column.Name);
        foreach (var row in Rows())
        {
            table.Rows.Add(row.Select(v=>v??DBNull.Value).ToArray());
            if(table.Rows.Count>=1000){await bulk.WriteToServerAsync(table,ct);table.Clear();}
        }
        if(table.Rows.Count>0) await bulk.WriteToServerAsync(table,ct);
        await using var publish=await ComandoMotorAsync(conexion, tx, "PUBLICAR",job.Id,job.Proceso,ct);
        publish.Parameters.AddWithValue("@Permitidos",JsonSerializer.Serialize(allowed));
        await publish.ExecuteNonQueryAsync(ct);
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, new ContextoOperacion(job.IdUsuario, null, null),
            "CONCILIACION", "CONCILIACION_LOTE", Id(job.Id), "PUBLICAR_CONCILIACION",
            "Resultados publicados con reglas MD Finanzas.",
            new { job.Id, Pagos = input.Pagos.Count, Parejas = result.Parejas.Count, SinCobertura = input.Pagos.Count == 0 }, ct);
        await tx.CommitAsync(ct);
    }
}
