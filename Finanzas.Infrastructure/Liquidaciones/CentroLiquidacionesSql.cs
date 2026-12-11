using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class CentroLiquidacionesSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion) : ICentroLiquidaciones
{
    private const int EstadoChequeActivo = 1233;

    private const string DesdeLiquidaciones = """
        FROM finanzas.Liquidacion l
        JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = l.idTipoLiquidacion
        JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = l.idEstadoActual
        """;

    private const string FiltroBase = """
        WHERE (@IdTipo IS NULL OR l.idTipoLiquidacion = @IdTipo)
          AND (@IdUbicacion IS NULL OR l.idUbicacion = @IdUbicacion)
          AND (@Estado IS NULL OR (l.idEstadoActual BETWEEN 1000 AND 1011 AND UPPER(e.codigo) = @Estado))
          AND (@Desde IS NULL OR l.fechaLiquidacion >= @Desde)
          AND (@Hasta IS NULL OR l.fechaLiquidacion <= @Hasta)
        """;

    private const string ColumnasLiquidacion = """
        l.idLiquidacion, l.numeroLiquidacion, l.idTipoLiquidacion, t.codigo AS tipoLiquidacionCodigo,
        t.nombre AS tipoLiquidacionNombre, l.idUbicacion, l.idUsuarioSolicitante, l.idUsuarioAprobador,
        l.fechaLiquidacion, l.montoTotal, l.montoAprobado, e.codigo AS estadoActual, l.fechaCreado
        """;

    public async Task<LiquidacionBootstrapResponse> ObtenerContextoAsync(CancellationToken ct)
    {
        var refs = await administracion.GetAsync<ReferenciasCentro>("api/internal/finanzas/centro-liquidaciones", ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió los catálogos del Centro de Liquidaciones.");
        const string sql = """
            SELECT idTipoLiquidacion, codigo, nombre, requiereCheque, requiereReintegro
            FROM finanzas.TipoLiquidacion WHERE estado = 1 ORDER BY nombre;
            SELECT idDescripcionLiquidacion, idTipoLiquidacion, nombre
            FROM finanzas.DescripcionLiquidacion WHERE estado = 1 ORDER BY nombre;
            SELECT idCheque, numeroCheque, saldoActual FROM finanzas.Cheque WHERE idEstado = @Estado ORDER BY numeroCheque;
            SELECT idTipoDocumentoSat AS Value, nombre AS Label FROM finanzas.TipoDocumentoSat WHERE estado = 1 ORDER BY nombre;
            """;
        await using var conexion = conexiones.CreateConnection();
        using var lector = await conexion.QueryMultipleAsync(new CommandDefinition(sql, new { Estado = EstadoChequeActivo }, cancellationToken: ct));
        var tipos = (await lector.ReadAsync<LiquidacionOptionResponse>()).AsList();
        var descripciones = (await lector.ReadAsync<DescripcionLiquidacionOptionResponse>()).AsList();
        var cheques = (await lector.ReadAsync<ChequeSql>()).Select(x =>
            new CatalogoOpcion(x.IdCheque, $"{x.NumeroCheque} - saldo {x.SaldoActual:n2}")).ToArray();
        var documentos = (await lector.ReadAsync<CatalogoOpcion>()).AsList();
        return new(tipos, descripciones, refs.Ubicaciones, refs.Regiones, refs.Departamentos, refs.Usuarios,
            cheques, [], [], documentos, refs.Bancos);
    }

    public async Task<CatalogoPagina<LiquidacionResumenResponse>> ListarAsync(ConsultaLiquidaciones consulta, CancellationToken ct)
    {
        var pagina = Math.Max(1, consulta.Page);
        var tamano = consulta.PageSize < 1 ? 10 : Math.Min(consulta.PageSize, 100);
        var termino = TextoOpcional(consulta.SearchTerm);
        var filtro = new
        {
            IdTipo = Positivo(consulta.IdTipoLiquidacion),
            IdUbicacion = Positivo(consulta.IdUbicacion),
            Estado = TextoOpcional(consulta.EstadoActual)?.ToUpperInvariant(),
            Desde = consulta.FechaInicio?.Date,
            Hasta = consulta.FechaFin?.Date,
        };
        await using var conexion = conexiones.CreateConnection();
        var ids = (await conexion.QueryAsync<Participantes>(new CommandDefinition($"""
            SELECT DISTINCT l.idUsuarioSolicitante, l.idUsuarioAprobador, l.idUbicacion
            {DesdeLiquidaciones}
            {FiltroBase};
            """, filtro, cancellationToken: ct))).AsList();
        if (ids.Count == 0)
            return new([], pagina, tamano, 0, 1);

        var usuarios = ids.Select(x => x.IdUsuarioSolicitante).Concat(ids.Select(x => x.IdUsuarioAprobador).OfType<int>());
        var directorio = await ObtenerDirectorioAsync(usuarios, ids.Select(x => x.IdUbicacion).OfType<int>(), termino, ct);
        const string filtroBusqueda = """
            AND l.idUsuarioSolicitante IN (SELECT value FROM OPENJSON(@Usuarios) WITH (value int '$'))
            AND (@Patron IS NULL OR l.numeroLiquidacion LIKE @Patron OR t.nombre LIKE @Patron OR t.codigo LIKE @Patron
                OR l.idUsuarioSolicitante IN (SELECT value FROM OPENJSON(@UsuariosEncontrados) WITH (value int '$'))
                OR l.idUbicacion IN (SELECT value FROM OPENJSON(@UbicacionesEncontradas) WITH (value int '$')))
            """;
        var parametros = new DynamicParameters(filtro);
        parametros.Add("Usuarios", JsonSerializer.Serialize(directorio.Usuarios.Select(x => x.Id)));
        parametros.Add("UsuariosEncontrados", JsonSerializer.Serialize(directorio.Usuarios.Where(x => x.Coincide).Select(x => x.Id)));
        parametros.Add("UbicacionesEncontradas", JsonSerializer.Serialize(directorio.Ubicaciones.Where(x => x.Coincide).Select(x => x.Id)));
        parametros.Add("Patron", termino is null ? null : $"%{termino}%");
        parametros.Add("Posicion", (long)(pagina - 1) * tamano);
        parametros.Add("Tamano", tamano);

        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT COUNT(*) {DesdeLiquidaciones} {FiltroBase} {filtroBusqueda};
            SELECT {ColumnasLiquidacion} {DesdeLiquidaciones} {FiltroBase} {filtroBusqueda}
            ORDER BY l.fechaCreado DESC, l.idLiquidacion DESC OFFSET @Posicion ROWS FETCH NEXT @Tamano ROWS ONLY;
            """, parametros, cancellationToken: ct));
        var total = await resultado.ReadSingleAsync<int>();
        var nombresUsuario = directorio.Usuarios.ToDictionary(x => x.Id, x => x.Nombre);
        var nombresUbicacion = directorio.Ubicaciones.ToDictionary(x => x.Id, x => x.Nombre);
        var items = (await resultado.ReadAsync<LiquidacionSql>()).Select(x => new LiquidacionResumenResponse(
            x.IdLiquidacion, x.NumeroLiquidacion, x.IdTipoLiquidacion, x.TipoLiquidacionCodigo, x.TipoLiquidacionNombre,
            x.IdUbicacion, Nombre(nombresUbicacion, x.IdUbicacion), x.IdUsuarioSolicitante,
            nombresUsuario.GetValueOrDefault(x.IdUsuarioSolicitante, string.Empty), x.IdUsuarioAprobador,
            Nombre(nombresUsuario, x.IdUsuarioAprobador), x.FechaLiquidacion, x.MontoTotal, x.MontoAprobado,
            x.EstadoActual, x.FechaCreado)).ToArray();
        return new(items, pagina, tamano, total, Math.Max(1, (int)Math.Ceiling(total / (double)tamano)));
    }

    public async Task<LiquidacionExpedienteResponse?> ObtenerAsync(int id, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT {ColumnasLiquidacion}, l.idCheque, l.observaciones, l.fechaEnvio, l.fechaAprobacion, l.fechaCierre
            {DesdeLiquidaciones} WHERE l.idLiquidacion = @Id;

            SELECT d.idLiquidacionDetalle, d.idDescripcionLiquidacion, dl.nombre AS descripcionLiquidacion,
                d.idCuentaContable, d.idFacturaSat, d.idDepartamento, d.fechaGasto, d.concepto, d.descripcion,
                d.monto, d.montoAprobado, e.codigo AS estadoDetalle, d.motivoRechazo, d.nombreLiquidador, d.numeroPlaca, d.kilometraje
            FROM finanzas.LiquidacionDetalle d
            JOIN finanzas.DescripcionLiquidacion dl ON dl.idDescripcionLiquidacion = d.idDescripcionLiquidacion
            LEFT JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = d.idEstadoDetalle
            WHERE d.idLiquidacion = @Id ORDER BY d.fechaGasto, d.idLiquidacionDetalle;

            SELECT h.idLiquidacionHistorialEstado, e.codigo AS estado, h.comentario, h.usuarioAccion, h.fechaAccion
            FROM finanzas.LiquidacionHistorialEstado h
            JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = h.idEstado
            WHERE h.idLiquidacion = @Id ORDER BY h.fechaAccion DESC, h.idLiquidacionHistorialEstado DESC;
            """, new { Id = id }, cancellationToken: ct));
        var cabecera = await resultado.ReadSingleOrDefaultAsync<LiquidacionSql>();
        if (cabecera is null)
            return null;

        var detalles = (await resultado.ReadAsync<LiquidacionDetalleResponse>()).AsList();
        var historial = (await resultado.ReadAsync<HistorialSql>()).AsList();
        var ids = historial.Select(x => x.UsuarioAccion).Append(cabecera.IdUsuarioSolicitante);
        if (cabecera.IdUsuarioAprobador is int aprobador)
            ids = ids.Append(aprobador);
        var refs = await ObtenerDirectorioAsync(ids, cabecera.IdUbicacion is int ubicacion ? [ubicacion] : [], null, ct);
        var usuarios = refs.Usuarios.ToDictionary(x => x.Id, x => x.Nombre);
        if (!usuarios.TryGetValue(cabecera.IdUsuarioSolicitante, out var solicitante))
            return null;

        var acciones = historial.Where(x => usuarios.ContainsKey(x.UsuarioAccion)).Select(x =>
            new LiquidacionHistorialEstadoResponse(x.IdLiquidacionHistorialEstado, x.Estado, x.Comentario, x.UsuarioAccion,
                usuarios[x.UsuarioAccion], x.FechaAccion)).ToArray();
        return new(cabecera.IdLiquidacion, cabecera.NumeroLiquidacion, cabecera.IdTipoLiquidacion, cabecera.TipoLiquidacionCodigo,
            cabecera.TipoLiquidacionNombre, null, null, cabecera.IdCheque, cabecera.IdUbicacion, refs.Ubicaciones.FirstOrDefault()?.Nombre,
            cabecera.IdUsuarioSolicitante, solicitante, cabecera.IdUsuarioAprobador, Nombre(usuarios, cabecera.IdUsuarioAprobador),
            cabecera.FechaLiquidacion, cabecera.MontoTotal, cabecera.MontoAprobado, cabecera.EstadoActual, cabecera.Observaciones,
            cabecera.FechaEnvio, cabecera.FechaAprobacion, cabecera.FechaCierre, detalles, acciones);
    }

    private async Task<Directorio> ObtenerDirectorioAsync(IEnumerable<int> usuarios, IEnumerable<int> ubicaciones, string? termino, CancellationToken ct) =>
        await administracion.PostAsync<Directorio>("api/internal/finanzas/directorio-liquidaciones",
            new { IdsUsuarios = usuarios.Distinct().ToArray(), IdsUbicaciones = ubicaciones.Distinct().ToArray(), Busqueda = termino }, ct)
        ?? throw new ExternalServiceUnavailableException("Administración no devolvió los nombres de usuarios y ubicaciones.");

    private static int? Positivo(int? valor) => valor is > 0 ? valor : null;
    private static string? TextoOpcional(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
    private static string? Nombre(IReadOnlyDictionary<int, string> directorio, int? id) =>
        id is int valor ? directorio.GetValueOrDefault(valor) : null;

    private sealed record ReferenciasCentro(CatalogoOpcion[] Ubicaciones, CatalogoOpcion[] Regiones,
        CatalogoOpcion[] Departamentos, CatalogoOpcion[] Usuarios, CatalogoOpcion[] Bancos);
    private sealed record Referencia(int Id, string Nombre, bool Coincide);
    private sealed record Directorio(Referencia[] Usuarios, Referencia[] Ubicaciones);
    private sealed record ChequeSql(int IdCheque, string NumeroCheque, decimal SaldoActual);
    private sealed record Participantes(int IdUsuarioSolicitante, int? IdUsuarioAprobador, int? IdUbicacion);
    private sealed record HistorialSql(int IdLiquidacionHistorialEstado, string Estado, string? Comentario, int UsuarioAccion, DateTime FechaAccion);

    private sealed class LiquidacionSql
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = string.Empty;
        public int IdTipoLiquidacion { get; init; }
        public string TipoLiquidacionCodigo { get; init; } = string.Empty;
        public string TipoLiquidacionNombre { get; init; } = string.Empty;
        public int? IdUbicacion { get; init; }
        public int IdUsuarioSolicitante { get; init; }
        public int? IdUsuarioAprobador { get; init; }
        public DateTime FechaLiquidacion { get; init; }
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = string.Empty;
        public DateTime FechaCreado { get; init; }
        public int? IdCheque { get; init; }
        public string? Observaciones { get; init; }
        public DateTime? FechaEnvio { get; init; }
        public DateTime? FechaAprobacion { get; init; }
        public DateTime? FechaCierre { get; init; }
    }
}
