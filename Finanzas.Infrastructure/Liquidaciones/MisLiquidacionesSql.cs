using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class MisLiquidacionesSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion) : IMisLiquidaciones
{
    public async Task<CajaChicaExpediente?> ExpedienteAsync(int idLiquidacion, int? propietario, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var referencia = await conexion.QuerySingleOrDefaultAsync<ReferenciaExpediente>(new CommandDefinition("""
            SELECT l.idUsuarioSolicitante, l.idUbicacion
            FROM finanzas.Liquidacion l
            INNER JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = l.idTipoLiquidacion
            WHERE l.idLiquidacion = @idLiquidacion AND t.codigo = 'CAJA_CHICA_RESTAURANTE'
                AND (@propietario IS NULL OR l.idUsuarioSolicitante = @propietario);
            """, new { idLiquidacion, propietario }, cancellationToken: ct));
        if (referencia is null)
            return null;

        var directorio = await ObtenerDirectorioAsync([], referencia.IdUbicacion is int ubicacion ? [ubicacion] : [], ct);
        var parametros = new DynamicParameters(new { IdLiquidacion = idLiquidacion, referencia.IdUsuarioSolicitante });
        parametros.Add("UbicacionesJson", UbicacionesJson(directorio));
        using var resultados = await EjecutarAsync(conexion, "finanzas.sp_CajaChicaRestaurante_ExpedienteDetalle", parametros, ct);
        var fila = await resultados.ReadSingleOrDefaultAsync<CabeceraExpediente>();
        if (fila is null)
            return null;

        var detalles = (await resultados.ReadAsync<DetalleExpediente>()).Select(MapearDetalle).ToArray();
        var historial = (await resultados.ReadAsync<HistorialExpediente>()).AsList();
        var ids = historial.Select(x => x.UsuarioAccion).Append(fila.IdUsuarioSolicitante)
            .Concat(new[] { fila.IdUsuarioAprobador }.OfType<int>()).Distinct().ToArray();
        var usuarios = (await ObtenerDirectorioAsync(ids, [], ct)).Usuarios.ToDictionary(x => x.Id, x => x.Nombre);
        if (!usuarios.TryGetValue(fila.IdUsuarioSolicitante, out var solicitante))
            return null;

        return MapearExpediente(fila, fila.UbicacionNombre, solicitante, usuarios, detalles, historial.Where(x => usuarios.ContainsKey(x.UsuarioAccion))
                .Select(x => new HistorialEstadoLiquidacion(x.IdLiquidacionHistorialEstado, x.Estado, x.Comentario,
                    x.UsuarioAccion, usuarios[x.UsuarioAccion], x.FechaAccion)).ToArray());
    }

    public async Task<IReadOnlyList<CajaChicaExpediente>> ExpedientesAsync(IReadOnlyList<int> ids, CancellationToken ct)
    {
        var solicitados = ids.Where(id => id > 0).Distinct().ToArray();
        if (solicitados.Length == 0)
            return [];

        await using var conexion = conexiones.CreateConnection();
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SET NOCOUNT ON;
            DECLARE @Caja TABLE (idLiquidacion int PRIMARY KEY);
            INSERT @Caja (idLiquidacion)
                SELECT l.idLiquidacion FROM finanzas.Liquidacion l
                JOIN finanzas.TipoLiquidacion t ON l.idTipoLiquidacion = t.idTipoLiquidacion
                JOIN OPENJSON(@ids) j ON l.idLiquidacion = TRY_CONVERT(int, j.value)
                WHERE t.codigo = 'CAJA_CHICA_RESTAURANTE';

            SELECT l.idLiquidacion, l.numeroLiquidacion, l.idCheque, c.numeroCheque,
                ISNULL(l.idUbicacion, 0) AS idUbicacion,
                CONVERT(int, CONVERT(char(8), l.fechaLiquidacion, 112)) AS idCalendarioSemana,
                CAST(l.fechaLiquidacion AS date) AS semanaFechaInicio,
                l.idUsuarioSolicitante, l.idUsuarioAprobador, l.montoTotal, l.montoAprobado,
                e.codigo AS estadoActual, l.observaciones, l.fechaCreado, l.fechaEnvio, l.fechaAprobacion
            FROM @Caja ids JOIN finanzas.Liquidacion l ON ids.idLiquidacion = l.idLiquidacion
            JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = l.idEstadoActual
            LEFT JOIN finanzas.Cheque c ON c.idCheque = l.idCheque;

            SELECT d.idLiquidacionDetalle, d.idLiquidacion, d.idCuentaContable, c.numeroCuenta AS cuentaNumero,
                c.descripcionCuenta AS cuentaDescripcion, d.idFacturaSat, f.serie, f.numeroFactura, f.nitEmisor,
                f.nombreEmisor, COALESCE(f.fechaEmision, r.fechaEmision) AS fechaEmision, f.estadoSat,
                d.concepto, d.descripcion, d.monto, d.montoAprobado, e.codigo AS estadoDetalle,
                d.motivoRechazo, d.idDocumentoNoFiscal, r.numeroDocumento, r.concepto AS conceptoDocumento,
                t.nombre AS tipoDocumentoNoFiscalNombre
            FROM @Caja ids JOIN finanzas.LiquidacionDetalle d ON ids.idLiquidacion = d.idLiquidacion
            LEFT JOIN finanzas.CuentaContable c ON c.idCuentaContable = d.idCuentaContable
            LEFT JOIN finanzas.FacturaSat f ON f.idFacturaSat = d.idFacturaSat
            LEFT JOIN finanzas.DocumentoNoFiscal r ON r.idDocumentoNoFiscal = d.idDocumentoNoFiscal
            LEFT JOIN finanzas.TipoDocumentoNoFiscal t ON t.idTipoDocumentoNoFiscal = r.idTipoDocumentoNoFiscal
            LEFT JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = d.idEstadoDetalle
            ORDER BY d.fechaGasto, d.idLiquidacionDetalle;

            SELECT h.idLiquidacionHistorialEstado, h.idLiquidacion, e.codigo AS estado, h.comentario,
                h.usuarioAccion, CAST(N'' AS nvarchar(200)) AS usuarioNombre, h.fechaAccion
            FROM @Caja ids JOIN finanzas.LiquidacionHistorialEstado h ON ids.idLiquidacion = h.idLiquidacion
            JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado = h.idEstado
            ORDER BY h.fechaAccion DESC, h.idLiquidacionHistorialEstado DESC;
            """, new { ids = JsonSerializer.Serialize(solicitados) }, cancellationToken: ct));
        var cabeceras = (await datos.ReadAsync<CabeceraExpediente>()).ToDictionary(x => x.IdLiquidacion);
        if (cabeceras.Count == 0)
            return [];
        var detalles = (await datos.ReadAsync<DetalleExpediente>()).ToLookup(x => x.IdLiquidacion, MapearDetalle);
        var historial = (await datos.ReadAsync<HistorialExpediente>()).ToLookup(x => x.IdLiquidacion);
        var idsUsuarios = cabeceras.Values.SelectMany(x => new[] { x.IdUsuarioSolicitante, x.IdUsuarioAprobador ?? 0 })
            .Concat(historial.SelectMany(x => x).Select(x => x.UsuarioAccion)).Where(id => id > 0).Distinct().ToArray();
        var directorio = await ObtenerDirectorioAsync(idsUsuarios,
            cabeceras.Values.Select(x => x.IdUbicacion).Where(id => id > 0).Distinct().ToArray(), ct);
        var usuarios = directorio.Usuarios.ToDictionary(x => x.Id, x => x.Nombre);
        var ubicaciones = directorio.Ubicaciones.ToDictionary(x => x.Id, x => x.Nombre);
        return solicitados.Where(cabeceras.ContainsKey).Select(id =>
        {
            var fila = cabeceras[id];
            return MapearExpediente(fila, ubicaciones.GetValueOrDefault(fila.IdUbicacion, "Sin ubicacion"),
                usuarios.GetValueOrDefault(fila.IdUsuarioSolicitante, $"Usuario {fila.IdUsuarioSolicitante}"),
                usuarios, detalles[id].ToArray(), historial[id].Select(x => new HistorialEstadoLiquidacion(
                    x.IdLiquidacionHistorialEstado, x.Estado, x.Comentario, x.UsuarioAccion,
                    usuarios.GetValueOrDefault(x.UsuarioAccion, $"Usuario {x.UsuarioAccion}"), x.FechaAccion)).ToArray());
        }).ToArray();
    }

    private static CajaChicaExpediente MapearExpediente(CabeceraExpediente fila, string ubicacion, string solicitante,
        IReadOnlyDictionary<int, string> usuarios, IReadOnlyList<DetalleExpedienteLiquidacion> detalles, IReadOnlyList<HistorialEstadoLiquidacion> historial) =>
        new(fila.IdLiquidacion, fila.NumeroLiquidacion, fila.IdCheque, fila.NumeroCheque, fila.IdUbicacion,
            ubicacion, fila.IdCalendarioSemana,
            fila.SemanaFechaInicio is DateTime fecha ? $"Fecha {fecha:dd/MM/yyyy}" : "Sin fecha",
            fila.SemanaFechaLimite ?? DateTime.MaxValue, fila.IdUsuarioSolicitante, solicitante,
            fila.IdUsuarioAprobador is int aprobador ? usuarios.GetValueOrDefault(aprobador) : null,
            fila.MontoTotal, fila.MontoAprobado, fila.EstadoActual, fila.Observaciones, fila.FechaCreado, fila.FechaEnvio,
            fila.FechaAprobacion, detalles, historial);

    private static DetalleExpedienteLiquidacion MapearDetalle(DetalleExpediente x) =>
        new(x.IdLiquidacionDetalle, x.IdCuentaContable, x.CuentaNumero, x.CuentaDescripcion, x.IdFacturaSat,
            x.Serie, x.NumeroFactura, x.NitEmisor, x.NombreEmisor, x.FechaEmision, x.EstadoSat, x.Concepto,
            x.Descripcion, x.Monto, x.MontoAprobado, x.EstadoDetalle, x.MotivoRechazo, x.IdDocumentoNoFiscal,
            x.NumeroDocumento, x.TipoDocumentoNoFiscalNombre, x.ConceptoDocumento);

    public async Task<CatalogoPagina<CajaChicaSemana>> SemanasAsync(int usuario, MisLiquidacionesConsulta consulta, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var directorio = await DirectorioAsync(conexion, usuario, ct);
        var parametros = Parametros(consulta);
        parametros.Add("IdUsuarioSolicitante", usuario);
        parametros.Add("UbicacionesJson", UbicacionesJson(directorio));
        using var datos = await EjecutarAsync(conexion, "finanzas.sp_CajaChicaRestaurante_MisLiquidacionesSemanas", parametros, ct);
        var filas = await datos.ReadAsync<CajaChicaSemana>();
        return (await datos.ReadSingleAsync<Paginacion>()).ConItems(filas.AsList());
    }

    public async Task<CatalogoPagina<CajaChicaListado>> ListarAsync(int usuario, int? semana, MisLiquidacionesConsulta consulta, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var directorio = await DirectorioAsync(conexion, usuario, ct);
        var parametros = Parametros(consulta);
        string procedimiento;
        if (semana is int idSemana)
        {
            procedimiento = "finanzas.sp_CajaChicaRestaurante_MisLiquidacionesSemanaDetalle";
            parametros.Add("IdUsuarioSolicitante", usuario);
            parametros.Add("IdCalendarioSemana", idSemana);
            parametros.Add("UbicacionesJson", UbicacionesJson(directorio));
            parametros.Add("NombreSolicitante", directorio.Usuarios.FirstOrDefault(x => x.Id == usuario)?.Nombre, DbType.String);
        }
        else
        {
            procedimiento = "finanzas.sp_CajaChicaRestaurante_BuildList";
            parametros.Add("SoloUsuario", usuario);
            parametros.Add("EstadoActual", consulta.EstadoActual, DbType.String, size: 50);
            parametros.Add("AdministracionJson", JsonSerializer.Serialize(new
            {
                Usuario = directorio.Usuarios.Select(x => new { idUsuario = x.Id, nombre = x.Nombre }),
                Ubicacion = directorio.Ubicaciones.Select(x => new { idUbicacion = x.Id, nombre = x.Nombre })
            }));
        }

        using var datos = await EjecutarAsync(conexion, procedimiento, parametros, ct);
        var filas = await datos.ReadAsync<Fila>();
        var usuarios = directorio.Usuarios.ToDictionary(x => x.Id, x => x.Nombre);
        var items = filas.Select(x => new CajaChicaListado(x.IdLiquidacion, x.NumeroLiquidacion, x.IdUbicacion, x.UbicacionNombre,
            x.SolicitanteNombre, x.IdUsuarioAprobador is int aprobador ? usuarios.GetValueOrDefault(aprobador) : x.AprobadorNombre,
            x.SemanaLabel, x.IdCalendarioSemana, x.TotalFacturas, x.MontoTotal, x.MontoAprobado, x.EstadoActual, x.FechaCreado, x.FechaEnvio)).ToArray();
        return (await datos.ReadSingleAsync<Paginacion>()).ConItems(items);
    }

    private async Task<Directorio> DirectorioAsync(IDbConnection conexion, int usuario, CancellationToken ct)
    {
        var referencias = await conexion.QueryAsync<Participantes>(new CommandDefinition("""
            SELECT DISTINCT l.idUbicacion,l.idUsuarioAprobador FROM finanzas.Liquidacion l
            INNER JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            WHERE l.idUsuarioSolicitante=@Usuario AND t.codigo='CAJA_CHICA_RESTAURANTE';
            """, new { Usuario = usuario }, cancellationToken: ct));
        return await ObtenerDirectorioAsync(
            referencias.Select(x => x.IdUsuarioAprobador).OfType<int>().Append(usuario).Distinct().ToArray(),
            referencias.Select(x => x.IdUbicacion).OfType<int>().Distinct().ToArray(), ct);
    }

    private async Task<Directorio> ObtenerDirectorioAsync(int[] idsUsuarios, int[] idsUbicaciones, CancellationToken ct) =>
        await administracion.PostAsync<Directorio>("api/internal/finanzas/directorio-liquidaciones",
            new { IdsUsuarios = idsUsuarios, IdsUbicaciones = idsUbicaciones }, ct)
        ?? throw new ExternalServiceUnavailableException("Administración no devolvió las referencias de Mis liquidaciones.");

    private static async Task<SqlMapper.GridReader> EjecutarAsync(IDbConnection conexion, string procedimiento,
        DynamicParameters parametros, CancellationToken ct)
    {
        try
        {
            return await conexion.QueryMultipleAsync(new CommandDefinition(procedimiento, parametros,
                commandType: CommandType.StoredProcedure, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2812 or 208 or 207 or 201 or 8144 or 8145)
        {
            throw new ExternalServiceUnavailableException("La consulta de Mis liquidaciones aún no está disponible en Finanzas.", ex);
        }
    }

    private static string UbicacionesJson(Directorio directorio) =>
        JsonSerializer.Serialize(directorio.Ubicaciones.Select(x => new { idUbicacion = x.Id, nombre = x.Nombre }));

    private static DynamicParameters Parametros(MisLiquidacionesConsulta consulta)
    {
        var parametros = new DynamicParameters(new { consulta.Page, consulta.PageSize });
        parametros.Add("SearchTerm", consulta.SearchTerm, DbType.String, size: 255);
        parametros.Add("FechaInicio", consulta.FechaInicio?.Date, DbType.Date);
        parametros.Add("FechaFin", consulta.FechaFin?.Date, DbType.Date);
        return parametros;
    }

    private sealed record Participantes(int? IdUbicacion, int? IdUsuarioAprobador);
    private sealed record ReferenciaExpediente(int IdUsuarioSolicitante, int? IdUbicacion);
    private sealed record Referencia(int Id, string Nombre);
    private sealed record Directorio(Referencia[] Usuarios, Referencia[] Ubicaciones);
    private sealed class CabeceraExpediente
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public int? IdCheque { get; init; }
        public string? NumeroCheque { get; init; }
        public int IdUbicacion { get; init; }
        public string UbicacionNombre { get; init; } = "";
        public int IdCalendarioSemana { get; init; }
        public DateTime? SemanaFechaInicio { get; init; }
        public DateTime? SemanaFechaLimite { get; init; }
        public int IdUsuarioSolicitante { get; init; }
        public int? IdUsuarioAprobador { get; init; }
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = "";
        public string? Observaciones { get; init; }
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaEnvio { get; init; }
        public DateTime? FechaAprobacion { get; init; }
    }

    private sealed record DetalleExpediente(
        int IdLiquidacionDetalle, int IdLiquidacion, int? IdCuentaContable, string? CuentaNumero, string? CuentaDescripcion,
        int? IdFacturaSat, string? Serie, string? NumeroFactura, string? NitEmisor, string? NombreEmisor, DateTime? FechaEmision,
        string? EstadoSat, string Concepto, string? Descripcion, decimal Monto, decimal? MontoAprobado, string? EstadoDetalle,
        string? MotivoRechazo, int? IdDocumentoNoFiscal, string? NumeroDocumento, string? ConceptoDocumento, string? TipoDocumentoNoFiscalNombre);

    private sealed record HistorialExpediente(
        int IdLiquidacionHistorialEstado, int IdLiquidacion, string Estado, string? Comentario,
        int UsuarioAccion, string UsuarioNombre, DateTime FechaAccion);
    private sealed class Paginacion
    {
        public int TotalCount { get; init; }
        public int Page { get; init; }
        public int PageSize { get; init; }
        public int TotalPages { get; init; }

        public CatalogoPagina<T> ConItems<T>(IReadOnlyList<T> items) => new(items, Page, PageSize, TotalCount, TotalPages);
    }

    private sealed class Fila
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public int IdUbicacion { get; init; }
        public string UbicacionNombre { get; init; } = "";
        public string SolicitanteNombre { get; init; } = "";
        public string? AprobadorNombre { get; init; }
        public int? IdUsuarioAprobador { get; init; }
        public string SemanaLabel { get; init; } = "";
        public int IdCalendarioSemana { get; init; }
        public int TotalFacturas { get; init; }
        public decimal MontoTotal { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string EstadoActual { get; init; } = "";
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaEnvio { get; init; }
    }
}
