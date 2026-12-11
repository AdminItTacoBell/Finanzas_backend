using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion,
    ComprobantesChequeS3 archivos, ILogger<ChequesSql> logger) : IConsultasCheques, IEscriturasCheques, ICapturaViaticosBodega,
    ICapturaCajaChica, IRevisionViaticosBodega, IRevisionCajaChica
{
    public async Task<ContextoCheques> ContextoAsync(int idUsuario, int? idPais, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct, idUsuario);
        var usuarios = referencias.Usuario.Where(x => x.Estado == 1)
            .Select(x => new OpcionCheque<int>(x.IdUsuario, x.Nombre)).ToArray();
        var bancos = referencias.Banco.Where(x => x.Estado == 1 && (idPais is null || x.IdPais == idPais))
            .Select(x => new OpcionCheque<int>(x.IdBanco, x.Nombre)).ToArray();
        var paises = referencias.Departamento.ToDictionary(x => x.IdDepartamento, x => x.IdPais);
        var municipios = referencias.Municipio.Where(x => paises.ContainsKey(x.IdDepartamento))
            .ToDictionary(x => x.IdMunicipio, x => paises[x.IdDepartamento]);
        var permitidas = referencias.UbicacionesPermitidas.ToHashSet();
        var ubicaciones = referencias.Ubicacion.Where(x => x.Estado == 1 &&
            municipios.TryGetValue(x.IdMunicipio, out var pais) && (idPais is null || pais == idPais) &&
            (permitidas.Count == 0 || permitidas.Contains(x.IdUbicacion))).ToArray();

        await using var conexion = conexiones.CreateConnection();
        var tipos = await conexion.QueryAsync<TipoLiquidacion>(new CommandDefinition("""
            SELECT idTipoLiquidacion, nombre, codigo
            FROM finanzas.TipoLiquidacion
            WHERE estado = 1 AND codigo IN ('VIATICO_BODEGA', 'CAJA_CHICA_RESTAURANTE')
            ORDER BY nombre;
            """, cancellationToken: ct));
        return new ContextoCheques(usuarios, bancos,
            ubicaciones.Select(x => new OpcionCheque<int>(x.IdUbicacion, EtiquetaUbicacion(x))).ToArray(),
            tipos.Select(x => new OpcionCheque<int>(x.IdTipoLiquidacion, x.Nombre)).ToArray(),
            tipos.Select(x => new TipoCheque(x.IdTipoLiquidacion, x.Codigo)).ToArray(),
            ubicaciones.Select(x => new UbicacionCheque(x.IdUbicacion, x.IdTipoUbicacion)).ToArray());
    }

    public async Task<CatalogoPagina<ChequeListado>> ListarAsync(ConsultaCheques consulta, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = Parametros(consulta.Page, consulta.PageSize, consulta.SearchTerm, referencias);
        parametros.Add("EstadoCheque", consulta.EstadoCheque, DbType.String, size: 50);
        parametros.Add("IdTipoLiquidacion", consulta.IdTipoLiquidacion, DbType.Int32);
        parametros.Add("IdPais", consulta.IdPais);
        await using var conexion = conexiones.CreateConnection();
        var pagina = await EjecutarAsync<ChequeListado>(conexion, "finanzas.sp_ChequesAdministracion_Listar", parametros, ct);
        if (pagina.Items.Count == 0)
            return pagina;

        var marcas = await conexion.QueryAsync<MarcaReintegro>(new CommandDefinition("""
            SELECT idCheque, esReintegro FROM finanzas.Cheque WHERE idCheque IN @Ids;
            """, new { Ids = pagina.Items.Select(x => x.IdCheque).ToArray() }, cancellationToken: ct));
        var reintegros = marcas.Where(x => x.EsReintegro).Select(x => x.IdCheque).ToHashSet();
        return pagina with { Items = pagina.Items.Select(x => x with { EsReintegro = reintegros.Contains(x.IdCheque) }).ToArray() };
    }

    public async Task<CatalogoPagina<CierreChequeListado>> CierresAsync(ConsultaCierresCheque consulta, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = Parametros(consulta.Page, consulta.PageSize, consulta.SearchTerm, referencias);
        parametros.Add("EstadoCierre", consulta.EstadoCierre, DbType.String, size: 50);
        parametros.Add("IdPais", consulta.IdPais);
        await using var conexion = conexiones.CreateConnection();
        return await EjecutarAsync<CierreChequeListado>(conexion, "finanzas.sp_ChequesAdministracion_ListarCierres", parametros, ct);
    }

    public async Task<CatalogoPagina<CierreChequeListado>> ReportesAsync(ConsultaReportesCheque consulta, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = Parametros(consulta.Page, consulta.PageSize, consulta.SearchTerm, referencias);
        parametros.Add("EstadoCierre", consulta.EstadoCierre, DbType.String, size: 50);
        parametros.Add("FechaFacturaInicio", consulta.FechaFacturaInicio?.Date, DbType.Date);
        parametros.Add("FechaFacturaFin", consulta.FechaFacturaFin?.Date, DbType.Date);
        parametros.Add("NombreLiquidador", consulta.NombreLiquidador, DbType.String, size: 255);
        parametros.Add("IdDepartamento", consulta.IdDepartamento, DbType.Int32);
        await using var conexion = conexiones.CreateConnection();
        return await EjecutarAsync<CierreChequeListado>(conexion, "finanzas.sp_ChequesAdministracion_ListarReportes", parametros, ct);
    }

    public async Task<FiltrosReportesCheque> FiltrosReportesAsync(CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var filas = await conexion.QueryAsync<ReferenciaLiquidador>(new CommandDefinition("""
            SELECT DISTINCT NULLIF(TRIM(d.nombreLiquidador), '') AS nombreLiquidador, d.idDepartamento
            FROM finanzas.LiquidacionDetalle d
            INNER JOIN finanzas.Liquidacion l ON l.idLiquidacion = d.idLiquidacion
            INNER JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = l.idTipoLiquidacion
            WHERE t.codigo = 'VIATICO_BODEGA' AND l.idCheque IS NOT NULL
              AND (d.nombreLiquidador IS NOT NULL OR d.idDepartamento IS NOT NULL);
            """, cancellationToken: ct));

        var nombres = filas.Select(x => x.NombreLiquidador).OfType<string>()
            .GroupBy(NormalizarLiquidador, StringComparer.Ordinal)
            .Select(grupo => grupo.OrderByDescending(TieneDiacriticos)
                .ThenBy(nombre => nombre, StringComparer.CurrentCultureIgnoreCase).First())
            .OrderBy(nombre => nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(nombre => new OpcionCheque<string>(nombre, nombre)).ToArray();
        var idsDepartamentos = filas.Select(x => x.IdDepartamento).OfType<int>().ToHashSet();
        var departamentos = idsDepartamentos.Count == 0
            ? Array.Empty<OpcionCheque<int>>()
            : (await ReferenciasAsync(ct)).Departamento.Where(x => idsDepartamentos.Contains(x.IdDepartamento))
                .Select(x => new OpcionCheque<int>(x.IdDepartamento, x.Nombre)).ToArray();
        return new FiltrosReportesCheque(nombres, departamentos);
    }

    public async Task<ComprobanteCierreCheque?> ComprobanteAsync(int idCierreCheque, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var archivo = await conexion.QuerySingleOrDefaultAsync<ComprobanteChequeReferencia>(new CommandDefinition("""
            SELECT idCheque,fotoComprobante FROM finanzas.CierreCheque WHERE idCierreCheque = @Id;
            """, new { Id = idCierreCheque }, cancellationToken: ct));
        return archivo is null ? null : archivos.Firmar(archivo.FotoComprobante, archivo.IdCheque, ct);
    }

    private async Task<Referencias> ReferenciasAsync(CancellationToken ct, int? idUsuario = null)
    {
        const string ruta = "api/internal/finanzas/cheques";
        var referencias = await administracion.GetAsync<Referencias>(
            idUsuario.HasValue ? $"{ruta}?idUsuario={idUsuario.Value}" : ruta, ct);
        return referencias ?? throw new ExternalServiceUnavailableException("No se pudieron consultar las referencias de cheques en Administración.");
    }

    private static async Task<CatalogoPagina<T>> EjecutarAsync<T>(DbConnection conexion, string procedimiento,
        DynamicParameters parametros, CancellationToken ct)
    {
        try
        {
            using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition(procedimiento, parametros,
                commandType: CommandType.StoredProcedure, cancellationToken: ct));
            var items = (await resultados.ReadAsync<T>()).AsList();
            var pagina = await resultados.ReadSingleAsync<Paginacion>();
            return new CatalogoPagina<T>(items, pagina.Page, pagina.PageSize, pagina.TotalCount, pagina.TotalPages);
        }
        catch (SqlException ex) when (ex.Number is 2812 or 208 or 207 or 201 or 8144 or 8145)
        {
            throw new ExternalServiceUnavailableException("La consulta de cheques aún no está disponible en Finanzas.", ex);
        }
    }

    private static DynamicParameters Parametros(int page, int pageSize, string? searchTerm, Referencias referencias)
    {
        var parametros = new DynamicParameters(new
        {
            Page = Math.Max(1, page),
            PageSize = pageSize < 1 ? 10 : Math.Min(100, pageSize),
            AdministracionJson = JsonSerializer.Serialize(new
            {
                Usuario = referencias.Usuario.Select(x => new { idUsuario = x.IdUsuario, nombre = x.Nombre }),
                Banco = referencias.Banco.Select(x => new { idBanco = x.IdBanco, codigoBanco = x.CodigoBanco, nombre = x.Nombre }),
                Ubicacion = referencias.Ubicacion.Select(x => new { idUbicacion = x.IdUbicacion, nombre = x.Nombre, idMunicipio = x.IdMunicipio }),
                Municipio = referencias.Municipio.Select(x => new { idMunicipio = x.IdMunicipio, idDepartamento = x.IdDepartamento }),
                Departamento = referencias.Departamento.Select(x => new { idDepartamento = x.IdDepartamento, idPais = x.IdPais })
            })
        });
        parametros.Add("SearchTerm", searchTerm, DbType.String, size: 255);
        return parametros;
    }

    private static string EtiquetaUbicacion(UbicacionReferencia ubicacion)
    {
        var prefijo = ubicacion.IdTipoUbicacion switch { 1 => "TB", 2 => "B", 3 => "CAR", 4 => "CC", _ => null };
        var codigo = prefijo is not null && int.TryParse(ubicacion.CodigoUbicacion, out var numero)
            ? $"{prefijo}{numero:00}" : ubicacion.CodigoUbicacion;
        return $"{codigo} - {ubicacion.Nombre}";
    }

    private static bool TieneDiacriticos(string nombre) =>
        nombre.Normalize(NormalizationForm.FormD).Any(x => CharUnicodeInfo.GetUnicodeCategory(x) == UnicodeCategory.NonSpacingMark);

    private static string NormalizarLiquidador(string nombre)
    {
        var espacios = string.Join(' ', nombre.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var caracteres = espacios.Normalize(NormalizationForm.FormD)
            .Where(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark).ToArray();
        return new string(caracteres).Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    private sealed record TipoLiquidacion(int IdTipoLiquidacion, string Nombre, string Codigo);
    private sealed record MarcaReintegro(int IdCheque, bool EsReintegro);
    private sealed record ComprobanteChequeReferencia(int IdCheque, string? FotoComprobante);
    private sealed record ReferenciaLiquidador(string? NombreLiquidador, int? IdDepartamento);
    private sealed record Paginacion(int TotalCount, int Page, int PageSize, int TotalPages);
    private sealed record UsuarioReferencia(int IdUsuario, string Nombre, int Estado);
    private sealed record BancoReferencia(int IdBanco, string? CodigoBanco, string Nombre, int IdPais, int Estado);
    private sealed record UbicacionReferencia(int IdUbicacion, string CodigoUbicacion, string Nombre, int IdMunicipio, int IdTipoUbicacion, int Estado);
    private sealed record MunicipioReferencia(int IdMunicipio, int IdDepartamento);
    private sealed record DepartamentoReferencia(int IdDepartamento, int IdPais, string Nombre, int Estado, int? IdRegion);
    private sealed record Referencias(UsuarioReferencia[] Usuario, BancoReferencia[] Banco, UbicacionReferencia[] Ubicacion,
        MunicipioReferencia[] Municipio, DepartamentoReferencia[] Departamento, int[] UbicacionesPermitidas, RegionCapturaBodega[]? Region,
        int[]? UbicacionesRestauranteAsignadas);
}
