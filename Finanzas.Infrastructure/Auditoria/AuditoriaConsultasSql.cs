using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Auditoria;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Infrastructure.Auditoria;

internal sealed class AuditoriaConsultasSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp) : IAuditoriaFinancieraService
{
    private const string Operaciones = "OPERACIONES";
    private const string Liquidaciones = "LIQUIDACIONES";
    private const string Historico = "api/internal/finanzas/auditoria-historica";

    private const string OperacionesSql = """
        SELECT idAuditoriaFinanciera AS Id,CASE WHEN entidad='CUENTA_CONTABLE' THEN 'CUENTAS_CONTABLES' ELSE 'OPERACIONES_FINANZAS' END AS Origen,
            modulo,entidad,idRegistro,CAST(NULL AS varchar(100)) AS IdLiquidacion,accion,descripcion,usuarioAccion,fechaAccion,
            ipOrigen,correlationId,estadoAnteriorJson,estadoNuevoJson,detalleJson,correlationId AS TextoAdicional
        FROM finanzas.AuditoriaFinanciera
        """;
    private const string LiquidacionesSql = """
        SELECT CONVERT(bigint,idLiquidacionAuditoria) AS Id,'LIQUIDACIONES' AS Origen,'LIQUIDACIONES' AS Modulo,
            tablaAfectada AS Entidad,idRegistroAfectado AS IdRegistro,CONVERT(varchar(100),idLiquidacion) AS IdLiquidacion,
            accion,descripcion,usuarioAccion,fechaAccion,ipOrigen,CAST(NULL AS varchar(100)) AS CorrelationId,
            CAST(NULL AS nvarchar(max)) AS EstadoAnteriorJson,estadoActual AS EstadoNuevoJson,detalleJson,detalleJson AS TextoAdicional
        FROM finanzas.LiquidacionAuditoria
        """;
    private const string FiltroSql = """
        WHERE (@FechaDesde IS NULL OR fechaAccion>=@FechaDesde) AND (@FechaHasta IS NULL OR fechaAccion<@FechaHasta)
            AND (@Modulo IS NULL OR modulo=@Modulo) AND (@Entidad IS NULL OR entidad=@Entidad)
            AND (@Accion IS NULL OR accion=@Accion) AND (@UsuarioAccion IS NULL OR usuarioAccion=@UsuarioAccion)
            AND (@IdRegistro IS NULL OR idRegistro=@IdRegistro OR IdLiquidacion=@IdRegistro)
            AND (@Buscar IS NULL OR descripcion LIKE @Buscar OR TextoAdicional LIKE @Buscar)
        """;

    public async Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>> GetPageAsync(
        AuditoriaFinancieraQuery query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var size = query.PageSize is 10 or 25 or 50 or >= 100 and <= 5000 ? query.PageSize : 25;
        if (query.Origen == Liquidaciones)
            return await ConsultarFinanzasAsync(query with { Page = page, PageSize = size }, cancellationToken);

        var lote = Math.Max(100, size);
        Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>> Finanzas(int p) =>
            ConsultarFinanzasAsync(query with { Page = p, PageSize = lote }, cancellationToken);
        async Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>> Erp(int p) =>
            await erp.PostAsync<CatalogoPagina<AuditoriaFinancieraListItemResponse>>(
                Historico, query with { Page = p, PageSize = lote }, cancellationToken)
            ?? throw new ExternalServiceUnavailableException("No se pudo consultar el historial de auditoría del ERP.");

        var primera = await Task.WhenAll(Erp(1), Finanzas(1));
        var heredado = new FlujoAuditoria(primera[0], Erp);
        var financiero = new FlujoAuditoria(primera[1], Finanzas);
        var total = primera[0].TotalCount + primera[1].TotalCount;
        var offset = ((long)page - 1) * size;
        var items = new List<AuditoriaFinancieraListItemResponse>(size);
        if (offset < total)
        {
            for (long i = 0; (heredado.Actual is not null || financiero.Actual is not null) && items.Count < size; i++)
            {
                var flujo = Primero(heredado.Actual, financiero.Actual) ? heredado : financiero;
                if (i >= offset) items.Add(flujo.Actual!);
                if (items.Count < size) await flujo.AvanzarAsync();
            }
        }
        return new(items, page, size, total, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
    }

    public async Task<AuditoriaFinancieraDetailResponse?> GetDetailAsync(long id, string origen, CancellationToken cancellationToken = default)
    {
        if (origen == Operaciones)
            return await erp.GetAsync<AuditoriaFinancieraDetailResponse>($"{Historico}/{id}", cancellationToken);

        await using var conexion = conexiones.CreateConnection();
        var sql = origen == Liquidaciones ? LiquidacionesSql : OperacionesSql;
        var fila = await conexion.QuerySingleOrDefaultAsync<Detalle>(new CommandDefinition($"""
            SELECT Id,Origen,modulo,entidad,idRegistro,IdLiquidacion,accion,descripcion,usuarioAccion,fechaAccion,
                ipOrigen,correlationId,estadoAnteriorJson,estadoNuevoJson,detalleJson
            FROM ({sql}) a WHERE Id=@Id AND Origen=@Origen;
            """, new { Id = id, Origen = origen }, cancellationToken: cancellationToken));
        if (fila is null) return null;
        var directorio = await ConsultarAutoresAsync([fila.UsuarioAccion], cancellationToken);
        var autor = Autor(directorio, fila.UsuarioAccion);
        return new(fila.Id, fila.Origen, fila.Modulo, Entidad(fila.Entidad), Registro(fila.IdRegistro, fila.IdLiquidacion),
            fila.Accion, fila.Descripcion, fila.UsuarioAccion, Nombre(fila.UsuarioAccion, autor), autor?.UsuarioNombre,
            fila.FechaAccion, fila.IpOrigen, fila.CorrelationId, fila.EstadoAnteriorJson, EsJson(fila.EstadoAnteriorJson),
            fila.EstadoNuevoJson, EsJson(fila.EstadoNuevoJson), fila.DetalleJson, EsJson(fila.DetalleJson));
    }

    public async Task<AuditoriaFinancieraFilterOptionsResponse> GetFilterOptionsAsync(string origen, CancellationToken cancellationToken = default)
    {
        await using var conexion = conexiones.CreateConnection();
        var sql = origen == Liquidaciones ? LiquidacionesSql : OperacionesSql;
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT DISTINCT modulo, COALESCE(NULLIF(entidad,''),'LIQUIDACION') AS Entidad FROM ({sql}) a;
            SELECT DISTINCT accion FROM ({sql}) a;
            """, cancellationToken: cancellationToken));
        var entidades = (await datos.ReadAsync<AuditoriaFinancieraEntidadOptionResponse>()).AsList();
        var acciones = (await datos.ReadAsync<string>()).AsList();

        if (origen == Operaciones)
        {
            var historico = await erp.GetAsync<AuditoriaFinancieraFilterOptionsResponse>($"{Historico}/filtros", cancellationToken)
                ?? throw new ExternalServiceUnavailableException("No se pudieron consultar los filtros del historial de auditoría.");
            entidades.AddRange(historico.Entidades);
            acciones.AddRange(historico.Acciones);
        }
        return new(origen == Liquidaciones ? [Liquidaciones] : entidades.Select(x => x.Modulo).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(),
            entidades.DistinctBy(x => (x.Modulo.ToUpperInvariant(), x.Entidad.ToUpperInvariant())).OrderBy(x => x.Modulo).ThenBy(x => x.Entidad).ToArray(),
            acciones.Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray());
    }

    private async Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>> ConsultarFinanzasAsync(AuditoriaFinancieraQuery consulta, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var sql = consulta.Origen == Liquidaciones ? LiquidacionesSql : OperacionesSql;
        var buscar = Texto(consulta.Search);
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT COUNT(*) FROM ({sql}) a {FiltroSql};
            SELECT Id,Origen,modulo,entidad,idRegistro,IdLiquidacion,accion,descripcion,usuarioAccion,fechaAccion,
                CONVERT(bit,CASE WHEN estadoAnteriorJson IS NOT NULL THEN 1 ELSE 0 END) AS TieneAnterior,
                CONVERT(bit,CASE WHEN estadoNuevoJson IS NOT NULL THEN 1 ELSE 0 END) AS TieneNuevo,
                CONVERT(bit,CASE WHEN detalleJson IS NOT NULL THEN 1 ELSE 0 END) AS TieneDetalle
            FROM ({sql}) a {FiltroSql}
            ORDER BY fechaAccion DESC,Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """, new
            {
                consulta.FechaDesde, consulta.FechaHasta, Modulo = Texto(consulta.Modulo), Entidad = Texto(consulta.Entidad),
                Accion = Texto(consulta.Accion), consulta.UsuarioAccion, IdRegistro = Texto(consulta.IdRegistro),
                Buscar = buscar is null ? null : $"%{buscar}%", Offset = ((long)consulta.Page - 1) * consulta.PageSize, consulta.PageSize
            }, cancellationToken: ct));
        var total = await datos.ReadSingleAsync<int>();
        var filas = (await datos.ReadAsync<Resumen>()).AsList();
        var autores = await ConsultarAutoresAsync(filas.Select(x => x.UsuarioAccion), ct);
        var items = filas.Select(x => new AuditoriaFinancieraListItemResponse(x.Id, x.Origen, x.Modulo, Entidad(x.Entidad),
            Registro(x.IdRegistro, x.IdLiquidacion), x.Accion, x.Descripcion, x.UsuarioAccion, Nombre(x.UsuarioAccion, Autor(autores, x.UsuarioAccion)),
            x.FechaAccion, x.TieneAnterior, x.TieneNuevo, x.TieneDetalle)).ToArray();
        return new(items, consulta.Page, consulta.PageSize, total, Math.Max(1, (int)Math.Ceiling(total / (double)consulta.PageSize)));
    }

    private async Task<Dictionary<int, Usuario>> ConsultarAutoresAsync(IEnumerable<int?> ids, CancellationToken ct)
    {
        var usuarios = ids.OfType<int>().Distinct().ToArray();
        if (usuarios.Length == 0) return [];
        var directorio = await erp.PostAsync<Directorio>("api/internal/finanzas/directorio-liquidaciones",
            new { IdsUsuarios = usuarios, IdsUbicaciones = Array.Empty<int>() }, ct)
            ?? throw new ExternalServiceUnavailableException("No se pudo consultar los usuarios de auditoría.");
        return directorio.Usuarios.ToDictionary(x => x.Id);
    }

    private static Usuario? Autor(Dictionary<int, Usuario> directorio, int? id) => id is int usuario ? directorio.GetValueOrDefault(usuario) : null;
    private static string Nombre(int? id, Usuario? usuario) => id is null ? "Sistema" : Texto(usuario?.Nombre) ?? "Usuario no disponible";
    private static string Entidad(string? entidad) => string.IsNullOrEmpty(entidad) ? "LIQUIDACION" : entidad;
    private static string Registro(string? registro, string? liquidacion) => string.IsNullOrEmpty(registro) ? liquidacion ?? "-" : registro;
    private static string? Texto(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    private static bool EsJson(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return true;
        try { using var documento = JsonDocument.Parse(texto); return true; }
        catch (JsonException) { return false; }
    }

    private static bool Primero(AuditoriaFinancieraListItemResponse? historico, AuditoriaFinancieraListItemResponse? finanzas) =>
        finanzas is null || (historico is not null && (historico.FechaAccion, historico.IdAuditoriaFinanciera)
            .CompareTo((finanzas.FechaAccion, finanzas.IdAuditoriaFinanciera)) >= 0);

    private sealed record Usuario(int Id, string Nombre, string? UsuarioNombre);
    private sealed record Directorio(Usuario[] Usuarios);
    private sealed record Resumen(long Id, string Origen, string Modulo, string? Entidad, string? IdRegistro, string? IdLiquidacion,
        string Accion, string? Descripcion, int? UsuarioAccion, DateTime FechaAccion, bool TieneAnterior, bool TieneNuevo, bool TieneDetalle);
    private sealed record Detalle(long Id, string Origen, string Modulo, string? Entidad, string? IdRegistro, string? IdLiquidacion,
        string Accion, string? Descripcion, int? UsuarioAccion, DateTime FechaAccion, string? IpOrigen, string? CorrelationId,
        string? EstadoAnteriorJson, string? EstadoNuevoJson, string? DetalleJson);

    private sealed class FlujoAuditoria(CatalogoPagina<AuditoriaFinancieraListItemResponse> primera,
        Func<int, Task<CatalogoPagina<AuditoriaFinancieraListItemResponse>>> cargar)
    {
        private CatalogoPagina<AuditoriaFinancieraListItemResponse> _pagina = primera;
        private int _posicion;
        internal AuditoriaFinancieraListItemResponse? Actual => _posicion < _pagina.Items.Count ? _pagina.Items[_posicion] : null;

        internal async Task AvanzarAsync()
        {
            ++_posicion;
            if (_posicion >= _pagina.Items.Count && _pagina.Page < _pagina.TotalPages)
            {
                _pagina = await cargar(_pagina.Page + 1);
                _posicion = 0;
            }
        }
    }
}
