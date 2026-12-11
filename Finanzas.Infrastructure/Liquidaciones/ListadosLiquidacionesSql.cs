using System.Data;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp) : IListadosLiquidaciones
{
    private const string EnRevisionFinanzas = "EN_REVISION_FINANZAS";
    private const string RevisionGerente = "REVISION_GERENTE";
    private const string Enviada = "ENVIADA";

    public async Task<ContextoCreacionOficina?> ContextoOficinaAsync(int? idPais, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition("""
            DECLARE @Tipo int;
            SELECT TOP(1) @Tipo=idTipoLiquidacion FROM finanzas.TipoLiquidacion
            WHERE estado=1 AND codigo IN ('VIATICO_OFICINA','VIATICO_EMPLEADO','CAJA_CHICA_CAR')
            ORDER BY CASE codigo WHEN 'VIATICO_OFICINA' THEN 0 WHEN 'VIATICO_EMPLEADO' THEN 1 ELSE 2 END,idTipoLiquidacion;
            SELECT idTipoLiquidacion,codigo,nombre FROM finanzas.TipoLiquidacion WHERE idTipoLiquidacion=@Tipo;
            SELECT idDescripcionLiquidacion,idTipoLiquidacion,nombre FROM finanzas.DescripcionLiquidacion
            WHERE estado=1 AND idTipoLiquidacion=@Tipo ORDER BY nombre;
            SELECT idTipoDocumentoNoFiscal AS value,nombre AS label FROM finanzas.TipoDocumentoNoFiscal WHERE estado=1 ORDER BY nombre;
            """, cancellationToken: ct));
        var tipo = await resultado.ReadSingleOrDefaultAsync<TipoContextoOficina>();
        if (tipo is null)
            return null;
        var gastos = (await resultado.ReadAsync<TipoGastoContextoOficina>()).AsList();
        var documentos = (await resultado.ReadAsync<CatalogoOpcion>()).AsList();
        var ruta = "api/internal/finanzas/viaticos-oficina/ubicaciones";
        if (idPais.HasValue)
            ruta += FormattableString.Invariant($"?idPais={idPais.Value}");
        var ubicaciones = await erp.GetAsync<CatalogoOpcion[]>(ruta, ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió las ubicaciones de Oficina.");
        return new(tipo.IdTipoLiquidacion, tipo.Codigo, tipo.Nombre, documentos, ubicaciones, gastos);
    }

    private sealed record TipoContextoOficina(int IdTipoLiquidacion, string Codigo, string Nombre);

    public async Task<CatalogoPagina<CajaChicaListado>> CajaChicaAsync(BandejaLiquidacion bandeja, FiltroLiquidacion filtro, CancellationToken ct)
    {
        var parametros = EstadoYFechas(filtro);
        parametros.Add("AplicarSoloEstados", true);
        parametros.Add("SoloEstadosCsv", bandeja == BandejaLiquidacion.Gerencia ? $"{RevisionGerente},{Enviada}" : EnRevisionFinanzas);
        parametros.Add("IdUbicacion", filtro.IdUbicacion, DbType.Int32);
        parametros.Add("NombreSolicitante", filtro.NombreSolicitante, DbType.String, size: 255);
        return await ConsultarAsync<FilaCajaChica, CajaChicaListado>("finanzas.sp_CajaChicaRestaurante_BuildList", parametros,
            fila => new(fila.IdLiquidacion, fila.NumeroLiquidacion, fila.IdUbicacion, fila.UbicacionNombre, fila.SolicitanteNombre,
                fila.AprobadorNombre, fila.SemanaLabel, fila.IdCalendarioSemana, fila.TotalFacturas, fila.MontoTotal,
                fila.MontoAprobado, fila.EstadoActual, fila.FechaCreado, fila.FechaEnvio), ct);
    }

    public async Task<CatalogoPagina<ViaticoOficinaListado>> OficinaAsync(BandejaLiquidacion bandeja, int usuario,
        FiltroLiquidacion filtro, CancellationToken ct)
    {
        var parametros = EstadoYFechas(filtro);
        var estados = bandeja switch
        {
            BandejaLiquidacion.Gerencia => Enviada,
            BandejaLiquidacion.Finanzas => EnRevisionFinanzas,
            _ => null
        };
        parametros.Add("SoloUsuario", bandeja == BandejaLiquidacion.Propias ? usuario : null, DbType.Int32);
        parametros.Add("AplicarSoloEstados", estados is not null);
        parametros.Add("SoloEstadosCsv", estados, DbType.String);
        return await ConsultarAsync<FilaOficina, ViaticoOficinaListado>("finanzas.sp_ViaticosOficina_BuildList", parametros,
            fila => new(fila.IdLiquidacion, fila.IdGrupoEnvio, fila.NumeroLiquidacion, fila.UbicacionNombre, fila.SolicitanteNombre,
                fila.SemanaLabel, fila.TotalFacturas, fila.TipoDocumento, fila.MontoTotal, fila.MontoAprobado,
                EstadoOficina(fila.EstadoActual),
                fila.FechaCreado, fila.FechaEnvio, fila.Concepto, fila.NombreEmisor), ct);
    }

    public Task<CatalogoPagina<ViaticoBodegaListado>> BodegaAsync(FiltroBodega filtro, CancellationToken ct)
    {
        var parametros = Basicos(filtro.Page, filtro.PageSize, filtro.SearchTerm);
        parametros.Add("IdCheque", filtro.IdCheque, DbType.Int32);
        Fecha(parametros, "FechaFacturaInicio", filtro.FechaFacturaInicio);
        Fecha(parametros, "FechaFacturaFin", filtro.FechaFacturaFin);
        Fecha(parametros, "FechaRegistroInicio", filtro.FechaRegistroInicio);
        Fecha(parametros, "FechaRegistroFin", filtro.FechaRegistroFin);
        return ConsultarAsync<ViaticoBodegaListado, ViaticoBodegaListado>("finanzas.sp_ViaticosBodega_MisLiquidaciones", parametros, fila => fila, ct);
    }

    public Task<CatalogoPagina<ViaticoBodegaRevision>> RevisarBodegaAsync(BandejaLiquidacion bandeja, FiltroLiquidacion filtro, CancellationToken ct)
    {
        var estado = string.IsNullOrWhiteSpace(filtro.EstadoActual)
            ? bandeja == BandejaLiquidacion.Gerencia ? RevisionGerente : EnRevisionFinanzas
            : string.Equals(filtro.EstadoActual, "TODAS", StringComparison.OrdinalIgnoreCase) ? null : filtro.EstadoActual;
        var parametros = EstadoYFechas(filtro with { EstadoActual = estado });
        parametros.Add("IdUbicacion", filtro.IdUbicacion, DbType.Int32);
        parametros.Add("NombreSolicitante", filtro.NombreSolicitante, DbType.String, size: 255);
        return ConsultarAsync<ViaticoBodegaRevision, ViaticoBodegaRevision>("finanzas.sp_ViaticosBodega_BuildList", parametros, fila => fila, ct);
    }

    public async Task<ViaticoOficinaExpediente?> ExpedienteOficinaAsync(int id, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var parametros = new DynamicParameters(new { IdLiquidacion = id });
        using var datos = await EjecutarAsync(conexion, "finanzas.sp_ViaticosOficina_ExpedienteDetalle", parametros, ct);
        var fila = await datos.ReadSingleOrDefaultAsync<Expediente>();
        if (fila is null)
            return null;
        var detalles = (await datos.ReadAsync<Detalle>()).Select(x => new ViaticoOficinaDetalle(
            x.IdLiquidacionDetalle, x.IdFacturaSat, x.IdDescripcionLiquidacion, x.DescripcionLiquidacionNombre,
            x.IdCuentaContable, x.CuentaNumero, x.CuentaDescripcion, x.Serie, x.NumeroFactura, x.NombreEmisor,
            x.NitEmisor, x.FechaEmision, x.EstadoSat, x.Concepto, x.Descripcion, x.Monto, x.MontoAprobado,
            x.EstadoDetalle, x.MotivoRechazo, x.ExcedeLimiteConsumo, x.IdDocumentoNoFiscal, x.NumeroDocumento,
            x.TipoDocumentoNoFiscalNombre, x.ConceptoDocumento)).ToArray();
        var historial = (await datos.ReadAsync<Historial>()).Select(x => x.ARespuesta()).ToArray();
        return new(fila.IdLiquidacion, fila.NumeroLiquidacion, fila.IdUbicacion.GetValueOrDefault(), fila.UbicacionNombre!,
            fila.IdCalendarioSemana, fila.SemanaFechaInicio is DateTime fecha ? $"Fecha {fecha:dd/MM/yyyy}" : "Sin fecha",
            fila.SemanaFechaLimite ?? DateTime.MaxValue, fila.IdUsuarioSolicitante, fila.SolicitanteNombre!,
            fila.MontoTotal, fila.MontoAprobado, EstadoOficina(fila.EstadoActual), fila.Observaciones, fila.FechaCreado,
            fila.FechaEnvio, fila.FechaAprobacion, detalles, historial);
    }

    public Task<CatalogoPagina<ViaticoOficinaReintegro>> ReintegrosOficinaAsync(
        int page, int pageSize, string? searchTerm, string? estadoReintegro, CancellationToken ct)
    {
        var parametros = Basicos(page, pageSize, searchTerm);
        parametros.Add("EstadoReintegro", estadoReintegro, DbType.String, size: 50);
        return ConsultarAsync<FilaReintegro, ViaticoOficinaReintegro>("finanzas.sp_ViaticosOficina_Reintegros", parametros,
            fila => new(fila.IdLiquidacionReintegro, fila.IdLiquidacion, fila.NumeroLiquidacion, fila.UbicacionNombre, 0,
                fila.SolicitanteNombre, fila.MontoReintegro ?? fila.MontoTotal, fila.IdUsuarioCuentaBancaria,
                fila.CuentaNombre, fila.CuentaNumero, fila.BancoNombre, fila.EstadoReintegro ?? "PENDIENTE_GENERACION",
                fila.EstadoActual, fila.FechaCreado, fila.FechaAprobacion, fila.FechaProgramadaPago, fila.FechaPago,
                fila.ReferenciaPago, null), ct);
    }

    public async Task<IReadOnlyList<ViaticoBodegaExpediente>> ExpedientesBodegaAsync(IReadOnlyList<int> ids, CancellationToken ct)
    {
        var solicitados = ids.Where(id => id > 0).Distinct().ToArray();
        if (solicitados.Length == 0)
            return [];

        await using var conexion = conexiones.CreateConnection();
        var parametros = new DynamicParameters(new { IdsLiquidacionCsv = string.Join(',', solicitados) });
        var parciales = (await conexion.QueryAsync<Parcial>(new CommandDefinition("""
            SELECT l.idLiquidacion, l.numeroParcial FROM finanzas.Liquidacion l
            INNER JOIN STRING_SPLIT(@ids, ',') i ON l.idLiquidacion = TRY_CONVERT(int, i.value)
            """, new { ids = string.Join(',', solicitados) }, cancellationToken: ct)))
            .ToDictionary(x => x.IdLiquidacion, x => x.NumeroParcial);
        using var datos = await EjecutarAsync(conexion, "finanzas.sp_ViaticosBodega_ExpedienteDetalle", parametros, ct);
        var cabeceras = (await datos.ReadAsync<Expediente>()).ToDictionary(x => x.IdLiquidacion);
        var detalles = (await datos.ReadAsync<Detalle>()).ToLookup(x => x.IdLiquidacion, x => new DetalleExpedienteLiquidacion(
            x.IdLiquidacionDetalle, x.IdCuentaContable, x.NumeroCuenta, x.DescripcionCuenta, x.IdFacturaSat, x.Serie,
            x.NumeroFactura, x.NitEmisor, x.NombreEmisor, x.FechaEmision, x.EstadoSat, x.Concepto, x.Descripcion,
            x.Monto, x.MontoAprobado, x.EstadoDetalle, x.MotivoRechazo, x.IdDocumentoNoFiscal, x.NumeroDocumento,
            x.TipoDocumentoNoFiscal, x.ConceptoDocumento));
        var historial = (await datos.ReadAsync<Historial>()).ToLookup(x => x.IdLiquidacion, x => x.ARespuesta());
        return solicitados.Where(cabeceras.ContainsKey).Select(id =>
        {
            var fila = cabeceras[id];
            return new ViaticoBodegaExpediente(fila.IdLiquidacion, fila.NumeroLiquidacion, fila.IdCheque, fila.NumeroCheque,
                fila.IdUbicacion, fila.NombreUbicacion!, fila.IdUsuarioSolicitante, fila.NombreSolicitante!,
                fila.NombreAprobador, fila.MontoTotal, fila.MontoAprobado, fila.EstadoActual, fila.Observaciones,
                fila.FechaCreado, fila.FechaAprobacion, detalles[id].ToArray(), historial[id].ToArray(), parciales.GetValueOrDefault(id));
        }).ToArray();
    }

    private async Task<CatalogoPagina<TItem>> ConsultarAsync<TFila, TItem>(string procedimiento, DynamicParameters parametros,
        Func<TFila, TItem> mapear, CancellationToken ct, JsonObject? referencias = null)
    {
        await using var conexion = conexiones.CreateConnection();
        using var resultados = await EjecutarAsync(conexion, procedimiento, parametros, ct, referencias);
        var items = (await resultados.ReadAsync<TFila>()).Select(mapear).ToArray();
        var pagina = await resultados.ReadSingleAsync<Paginacion>();
        return new(items, pagina.Page, pagina.PageSize, pagina.TotalCount, pagina.TotalPages);
    }

    private async Task<SqlMapper.GridReader> EjecutarAsync(IDbConnection conexion, string procedimiento, DynamicParameters parametros,
        CancellationToken ct, JsonObject? referencias = null, IDbTransaction? transaccion = null)
    {
        referencias ??= await LeerReferenciasLiquidacionesAsync(ct);
        parametros.Add("AdministracionJson", referencias.ToJsonString(), DbType.String, size: -1);
        try
        {
            return await conexion.QueryMultipleAsync(new CommandDefinition(procedimiento, parametros, transaccion,
                commandType: CommandType.StoredProcedure, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2812 or 208 or 207 or 201 or 8144 or 8145)
        {
            throw new ExternalServiceUnavailableException("El listado de liquidaciones no está disponible en Finanzas.", ex);
        }
    }

    private async Task<JsonObject> LeerReferenciasLiquidacionesAsync(CancellationToken ct) =>
        await erp.GetAsync<JsonObject>("api/internal/finanzas/listados-liquidaciones", ct)
        ?? throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del listado de liquidaciones.");

    private static DynamicParameters Basicos(int page, int pageSize, string? search)
    {
        var parametros = new DynamicParameters(new { Page = page, PageSize = pageSize });
        parametros.Add("SearchTerm", search, DbType.String, size: 255);
        return parametros;
    }

    private static DynamicParameters EstadoYFechas(FiltroLiquidacion filtro)
    {
        var parametros = Basicos(filtro.Page, filtro.PageSize, filtro.SearchTerm);
        parametros.Add("EstadoActual", filtro.EstadoActual, DbType.String, size: 50);
        Fecha(parametros, "FechaInicio", filtro.FechaInicio);
        Fecha(parametros, "FechaFin", filtro.FechaFin);
        return parametros;
    }

    private static void Fecha(DynamicParameters parametros, string nombre, DateTime? valor) => parametros.Add(nombre, valor?.Date, DbType.Date);

    private static string EstadoOficina(string estado) =>
        string.Equals(estado, "BORRADOR", StringComparison.OrdinalIgnoreCase) ? Enviada : estado;

    private sealed record Parcial(int IdLiquidacion, int? NumeroParcial);
    private sealed record FilaReintegro(
        int IdLiquidacion, string NumeroLiquidacion, decimal MontoTotal, decimal? MontoAprobado, string EstadoActual,
        DateTime? FechaAprobacion, DateTime FechaCreado, string SolicitanteNombre, string UbicacionNombre,
        int? IdLiquidacionReintegro, int? IdUsuarioCuentaBancaria, decimal? MontoReintegro, DateTime? FechaProgramadaPago,
        DateTime? FechaPago, string? ReferenciaPago, string? EstadoReintegro, string? CuentaNombre, string? CuentaNumero, string? BancoNombre);
    private sealed class Expediente
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public int? IdCheque { get; init; }
        public string? NumeroCheque { get; init; }
        public int? IdUbicacion { get; init; }
        public string? UbicacionNombre { get; init; }
        public string? NombreUbicacion { get; init; }
        public int IdCalendarioSemana { get; init; }
        public DateTime? SemanaFechaInicio { get; init; }
        public DateTime? SemanaFechaLimite { get; init; }
        public int IdUsuarioSolicitante { get; init; }
        public string? SolicitanteNombre { get; init; }
        public string? NombreSolicitante { get; init; }
        public string? NombreAprobador { get; init; }
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = "";
        public string? Observaciones { get; init; }
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaEnvio { get; init; }
        public DateTime? FechaAprobacion { get; init; }
    }

    private sealed class Detalle
    {
        public int IdLiquidacion { get; init; }
        public int IdLiquidacionDetalle { get; init; }
        public int? IdFacturaSat { get; init; }
        public int? IdDescripcionLiquidacion { get; init; }
        public string? DescripcionLiquidacionNombre { get; init; }
        public int? IdCuentaContable { get; init; }
        public string? CuentaNumero { get; init; }
        public string? CuentaDescripcion { get; init; }
        public string? NumeroCuenta { get; init; }
        public string? DescripcionCuenta { get; init; }
        public string? Serie { get; init; }
        public string? NumeroFactura { get; init; }
        public string? NombreEmisor { get; init; }
        public string? NitEmisor { get; init; }
        public DateTime? FechaEmision { get; init; }
        public string? EstadoSat { get; init; }
        public string Concepto { get; init; } = "";
        public string? Descripcion { get; init; }
        public decimal Monto { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string? EstadoDetalle { get; init; }
        public string? MotivoRechazo { get; init; }
        public bool ExcedeLimiteConsumo { get; init; }
        public int? IdDocumentoNoFiscal { get; init; }
        public string? NumeroDocumento { get; init; }
        public string? TipoDocumentoNoFiscal { get; init; }
        public string? TipoDocumentoNoFiscalNombre { get; init; }
        public string? ConceptoDocumento { get; init; }
    }

    private sealed class Historial
    {
        public int IdLiquidacion { get; init; }
        public int IdLiquidacionHistorialEstado { get; init; }
        public string Estado { get; init; } = "";
        public string? Comentario { get; init; }
        public int UsuarioAccion { get; init; }
        public string? NombreUsuarioAccion { get; init; }
        public string? UsuarioNombre { get; init; }
        public DateTime FechaAccion { get; init; }

        public HistorialEstadoLiquidacion ARespuesta() =>
            new(IdLiquidacionHistorialEstado, Estado, Comentario, UsuarioAccion, NombreUsuarioAccion ?? UsuarioNombre!, FechaAccion);
    }

    private sealed record Paginacion(int TotalCount, int Page, int PageSize, int TotalPages);
    private sealed class FilaCajaChica
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public int IdUbicacion { get; init; }
        public string UbicacionNombre { get; init; } = "";
        public string SolicitanteNombre { get; init; } = "";
        public string? AprobadorNombre { get; init; }
        public string SemanaLabel { get; init; } = "";
        public int IdCalendarioSemana { get; init; }
        public int TotalFacturas { get; init; }
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = "";
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaEnvio { get; init; }
    }

    private sealed class FilaOficina
    {
        public int IdLiquidacion { get; init; }
        public Guid? IdGrupoEnvio { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public string UbicacionNombre { get; init; } = "";
        public string SolicitanteNombre { get; init; } = "";
        public string SemanaLabel { get; init; } = "";
        public int TotalFacturas { get; init; }
        public string TipoDocumento { get; init; } = "";
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = "";
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaEnvio { get; init; }
        public string? Concepto { get; init; }
        public string? NombreEmisor { get; init; }
    }
}
