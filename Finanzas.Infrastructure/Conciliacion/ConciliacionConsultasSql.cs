using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion,
    ILogger<ConciliacionConsultasSql> logger, OriginalesConciliacionS3 originales, IOptions<ConciliacionPreparacionOptions> opciones)
    : IConciliacionConsultas, IConciliacionGestion, IConciliacionRecepcion, IConciliacionProcesamiento
{
    private const string Portal = "finanzas.ConciliacionVentasPortal";
    private const string CoincidenciasCredomatic = "finanzas.ConciliacionCredomaticCoincidencias";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Catalogos =
        ["paises", "usuarios", "departamentos", "municipios", "estadosFactura", "tiposPago", "destinos", "restaurantes", "puntosVenta"];
    private string? _referencias;
    private readonly IFinanceDbConnectionFactory _conexiones = conexiones;
    private readonly ILogger<ConciliacionConsultasSql> _logger = logger;
    private readonly OriginalesConciliacionS3 _originales = originales;
    private readonly ErpInternalApiClient _administracion = administracion;
    private readonly ConciliacionPreparacionOptions _reglas = opciones.Value;

    public async Task<IReadOnlyList<EstadoCorteConciliacion>> EstadosDeCorteAsync(CancellationToken ct)
    {
        await using var conexion = _conexiones.CreateConnection();
        return (await conexion.QueryAsync<EstadoCorteConciliacion>(new CommandDefinition("""
            SELECT CONVERT(int,idCatalogoEstado) AS Value,codigo AS Label FROM finanzas.CatalogoEstado
            WHERE modulo='CONCILIACION' AND tipoEstado='LOTE' ORDER BY idCatalogoEstado;
            """, cancellationToken: ct))).AsList();
    }

    public async Task<CatalogoPagina<ConciliacionResponse>> ListarAsync(AlcanceConciliacion alcance, CancellationToken ct)
    {
        var (filas, total, _) = await EjecutarLecturaAsync(Portal, ParametrosPortal("HISTORICO", alcance), ct);
        return new(filas.Select(Mapear<ConciliacionResponse>).ToArray(), alcance.Page, alcance.PageSize,
            total, TotalPaginas(total, alcance.PageSize));
    }

    public async Task<ConciliacionResponse?> ObtenerAsync(int id, AlcanceConciliacion alcance, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarLecturaAsync(Portal, [.. ParametrosPortal("DETALLE", alcance), P("@IdConciliacion", id)], ct);
        return filas.Count == 0 ? null : Mapear<ConciliacionResponse>(filas[0]);
    }

    public async Task<ConciliacionProgresoResponse?> ProgresoAsync(int id, AlcanceConciliacion alcance, CancellationToken ct)
    {
        if (await ObtenerAsync(id, alcance, ct) is null)
            return null;
        var (filas, _, _) = await EjecutarLecturaAsync("finanzas.ConciliacionVentasPreparacion",
            [P("@Accion", "PROGRESO"), P("@IdConciliacion", id)], ct);
        return filas.Count == 0 ? null : Mapear<ConciliacionProgresoResponse>(filas.Single());
    }

    public async Task<IReadOnlyList<ConciliacionArchivoResponse>> ArchivosAsync(int id, AlcanceConciliacion alcance, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarLecturaAsync(Portal, [.. ParametrosPortal("ARCHIVOS", alcance), P("@IdConciliacion", id)], ct);
        return filas.Select(Mapear<ConciliacionArchivoResponse>).ToArray();
    }

    public async Task<IReadOnlyList<ConciliacionObservacionTienda>> ObservacionesAsync(int id, AlcanceConciliacion alcance, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarLecturaAsync("finanzas.ConciliacionVentasObservacionesTiendas",
            [.. ParametrosAlcance(alcance), P("@IdConciliacion", id)], ct);
        return filas.Select(Mapear<ConciliacionObservacionTienda>).ToArray();
    }

    public async Task<ConciliacionTablaResponse> VistaAsync(int id, string vista, int? idRestaurante, AlcanceConciliacion alcance, CancellationToken ct)
    {
        if (vista == "COINCIDENCIAS_CREDOMATIC")
        {
            if (alcance.Desde is null || alcance.Desde.Value.Date != alcance.Hasta?.Date || idRestaurante is null or <= 0)
                throw new InvalidOperationException("Selecciona un restaurante y un día de negocio.");
            var tamano = Math.Min(alcance.PageSize, 100);
            var (coincidencias, cantidad, campos) = await EjecutarLecturaAsync(CoincidenciasCredomatic,
                [.. ParametrosAlcance(alcance), P("@IdConciliacion", id), P("@IdRestaurante", idRestaurante),
                    P("@Dia", alcance.Desde.Value.Date), P("@Consolidado", alcance.Consolidado),
                    P("@Page", alcance.Page), P("@PageSize", tamano)], ct, esVista: true);
            return new(coincidencias, alcance.Page, tamano, cantidad, TotalPaginas(cantidad, tamano), campos);
        }

        var busqueda = alcance.Buscar?.Trim();
        if (busqueda?.Length > 200)
            throw new InvalidOperationException("La búsqueda admite hasta 200 caracteres.");
        var parametros = new List<SqlParameter>(ParametrosAlcance(alcance))
        {
            P("@IdConciliacion", id), P("@Vista", vista), P("@IdRestaurante", idRestaurante),
            P("@Desde", alcance.Desde), P("@Hasta", alcance.Hasta), P("@Page", alcance.Page), P("@PageSize", alcance.PageSize),
        };
        if (alcance.Consolidado) parametros.Add(P("@Consolidado", true));
        if (!string.IsNullOrEmpty(busqueda)) parametros.Add(P("@Buscar", busqueda));
        var (filas, total, columnas) = await EjecutarLecturaAsync("finanzas.ConciliacionVentasReportes", parametros, ct, esVista: true);
        return new(filas, alcance.Page, alcance.PageSize, total, TotalPaginas(total, alcance.PageSize), columnas);
    }

    private async Task<(List<Dictionary<string, object?>> Filas, int Total, List<ConciliacionColumna> Columnas)> EjecutarLecturaAsync(
        string procedimiento, IReadOnlyCollection<SqlParameter> parametros, CancellationToken ct, bool esVista = false)
    {
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        return await EjecutarAsync(conexion, null, procedimiento, parametros, ct, esVista);
    }

    private async Task<(List<Dictionary<string, object?>> Filas, int Total, List<ConciliacionColumna> Columnas)> EjecutarAsync(
        DbConnection conexion, DbTransaction? transaccion, string procedimiento,
        IReadOnlyCollection<SqlParameter> parametros, CancellationToken ct, bool esVista = false, int? tiempoMaximo = null)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = procedimiento;
        comando.CommandType = CommandType.StoredProcedure;
        comando.CommandTimeout = tiempoMaximo ?? (esVista ? 60 : 30);
        foreach (var parametro in parametros)
            comando.Parameters.Add(parametro);
        if (procedimiento is not ("finanzas.ConciliacionVentasConsolidar" or "finanzas.ConciliacionVentasGuardarNormalizado" or CoincidenciasCredomatic))
            comando.Parameters.Add(new SqlParameter("@ReferenciasConciliacionJson", SqlDbType.NVarChar, -1) { Value = await ObtenerReferenciasAsync(ct) });
        try
        {
            await using var reader = await comando.ExecuteReaderAsync(ct);
            var columnas = esVista ? DescribeReport(reader) : [];
            var filas = new List<Dictionary<string, object?>>();
            var total = 0;
            while (await reader.ReadAsync(ct))
            {
                var fila = new Dictionary<string, object?>();
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    var nombre = reader.GetName(i);
                    var valor = await reader.IsDBNullAsync(i, ct) ? null : reader.GetValue(i);
                    if (nombre == "totalCount")
                        total = Convert.ToInt32(valor, CultureInfo.InvariantCulture);
                    else
                        fila[nombre] = esVista && nombre == "observacion" && valor is string texto ? TextoFinanciero(texto) : valor;
                }
                filas.Add(fila);
            }
            while (await reader.NextResultAsync(ct)) { }
            return (filas, total, columnas);
        }
        catch (SqlException ex) when (ex.Number is 51306 or 52001 or 52101)
        {
            throw new KeyNotFoundException("Corte no encontrado o fuera del alcance.", ex);
        }
        catch (SqlException ex) when (ex.Number == 52104)
        {
            throw new ConciliacionConflictoException(ex.Message, ex);
        }
        catch (SqlException ex) when (ex.Number is >= 51300 and <= 51315 or >= 51600 and <= 51620
            or >= 51700 and <= 51730 or >= 52000 and <= 52020 or >= 52100 and <= 52120 or >= 52200 and <= 52220)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        catch (SqlException ex) when (ex.Number is 2812 or 208 or 207 or 201 or 8144 or 8145 or -2)
        {
            throw new ExternalServiceUnavailableException("La consulta de Conciliación no está disponible. Intenta nuevamente o reduce el rango de fechas.", ex);
        }
    }

    private async Task<string> ObtenerReferenciasAsync(CancellationToken ct)
    {
        if (_referencias is not null)
            return _referencias;
        var referencias = await _administracion.GetAsync<JsonObject>("api/internal/finanzas/conciliacion", ct);
        if (referencias is null || Catalogos.Any(catalogo => referencias[catalogo] is not JsonArray))
            throw new ExternalServiceUnavailableException("Administración no devolvió las referencias de Conciliación.");
        return _referencias = referencias.ToJsonString();
    }

    private static SqlParameter[] ParametrosAlcance(AlcanceConciliacion alcance) =>
        [P("@IdPais", alcance.IdPais), P("@Permitidos", JsonSerializer.Serialize(alcance.Permitidos))];

    private static SqlParameter[] ParametrosPortal(string accion, AlcanceConciliacion alcance) =>
        [.. ParametrosAlcance(alcance), P("@Accion", accion), P("@Proveedor", alcance.Proveedor), P("@Estado", alcance.Estado),
            P("@Desde", alcance.Desde), P("@Hasta", alcance.Hasta), P("@Page", alcance.Page), P("@PageSize", alcance.PageSize)];

    private static SqlParameter P(string nombre, object? valor) => new(nombre, valor ?? DBNull.Value);
    private static T Mapear<T>(Dictionary<string, object?> fila) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(fila, Json), Json)!;
    private static int TotalPaginas(int total, int tamano) => Math.Max(1, (int)Math.Ceiling(total / (double)tamano));

    private static readonly HashSet<string> MoneyColumns = ["registrado","liquidado","diferencia","montoDiferencia",
        "importe","saldoAnterior","diferenciaFinal","transito","diferenciaNeta","pendienteRevision","sinRegistro","acreditado",
        "comision","ivaVenta","ivaComision","retencion","otrosAjustes","totalDescuentos","neto","netoOriginal","consumo","monto","montoDetalleInformativo","montoMovimiento","sumaDetalle",
        "montoPagado","montoPendiente","montoEspera"];
    private static readonly Dictionary<string,string> Labels = new()
    {
        ["importe"]="Importe",["tasa"]="Tasa",["concepto"]="Concepto",["marca"]="Marca de tarjeta",
        ["fecha"]="Fecha de venta",["operacionInterna"]="Fecha/hora BellConnect",["registrado"]="BellConnect",
        ["fechaNegocioAplicada"]="Día de negocio",["fechaVenta"]="Fecha de venta del adquirente",
        ["liquidado"]="Adquirente · bruto",["autorizacion"]="Autorización BellConnect",["afiliacion"]="Afiliación BellConnect",
        ["tarjeta"]="Tarjeta BellConnect",["tarjetaExterna"]="Tarjeta adquirente",["coincidencia"]="Calidad del cruce",
        ["autorizacionExterna"]="Autorización adquirente",["afiliacionExterna"]="Afiliación adquirente",
        ["ivaComision"]="IVA sobre comisión (calculado en Credomatic)",["retencion"]="Retención IVA (calculada en Credomatic)",
        ["montoDiferencia"]="Diferencia de monto",["fechaAcreditacion"]="Fecha de acreditación",["acreditado"]="Acreditado este día",
        ["diferencia"]="Diferencia venta vs. acreditación",["estadoRevision"]="Seguimiento",
        ["codigoComercio"]="Código de comercio",["otrosAjustes"]="Otros/ajustes no explicados",["nombreCajero"]="Cajero",
        ["idFacturaPago"]="Pago BellConnect",["clasificacion"]="Situación del pendiente",
        ["tipoPendiente"]="Tipo",["explicacion"]="Explicación",["tipoPartida"]="Partida",
        ["pagadas"]="Pagadas",["montoPagado"]="Monto pagado",["pendientes"]="Pendientes",["montoPendiente"]="Monto pendiente",
        ["enEspera"]="En espera / tránsito",["montoEspera"]="Monto en espera / tránsito",["tasaPagado"]="% pagado",
        ["facturas"]="Facturas y POS", ["operacionPos"]="Fecha y hora POS", ["operacionBanco"]="Fecha y hora Credomatic",
        ["tiendaCobroId"]="Restaurante del cobro", ["terminalPos"]="Terminal POS", ["terminalBanco"]="Terminal Credomatic",
        ["destinoPos"]="Destino de la venta", ["fechaPago"]="Fecha de pago", ["cortePublicado"]="Corte publicado",
        ["diferenciaMinutos"]="Minutos de diferencia", ["coincidenciasDelCobro"]="Coincidencias del cobro en la consulta",
    };

    private static List<ConciliacionColumna> DescribeReport(DbDataReader reader)
    {
        var columns=new List<ConciliacionColumna>();
        for(var i=0;i<reader.FieldCount;i++)
        {
            var key=reader.GetName(i);if(key=="totalCount")continue;
            var type=MoneyColumns.Contains(key)?"moneda":key.StartsWith("tasa",StringComparison.Ordinal)?"porcentaje":
                reader.GetFieldType(i)==typeof(DateTime)?"fecha":reader.GetFieldType(i)==typeof(bool)?"booleano":
                reader.GetFieldType(i)==typeof(decimal)||reader.GetFieldType(i)==typeof(int)||reader.GetFieldType(i)==typeof(long)?"numero":"texto";
            columns.Add(new(key,Labels.GetValueOrDefault(key)??Regex.Replace(key,"([A-Z])"," $1").Trim(),type,
                key is "idCorteOrigen" or "notasDelRango" or "id" or "versionRegistro" or "idEstadoRevision" or "idEstadoPago" or "requiereValidacion" or "estadoRevision" or "comentarioRevision" or "nombreArchivo"));
        }
        return columns;
    }

    private static string TextoFinanciero(string value)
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
}
