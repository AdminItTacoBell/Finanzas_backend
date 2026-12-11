using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Catalogos;

internal sealed class CatalogosLiquidacionesSql(IFinanceDbConnectionFactory conexiones) : ICatalogosLiquidaciones
{
    public async Task<CatalogoPagina<CatalogoRegistro>> ListarAsync(
        CatalogoLiquidacion catalogo, int page, int pageSize, string? search, CancellationToken ct)
    {
        var tabla = ObtenerTabla(catalogo);
        var pagina = Math.Max(1, page);
        var filasPorPagina = pageSize < 1 ? 10 : Math.Min(pageSize, 100);
        var filtroCodigo = tabla.TieneCodigo ? "OR CHARINDEX(@Termino, codigo) > 0" : "";
        var where = $"WHERE @Termino IS NULL OR CHARINDEX(@Termino, nombre) > 0 OR CHARINDEX(@Termino, descripcion) > 0 {filtroCodigo}";
        var sql = $"""
            SELECT COUNT(*) FROM {tabla.Nombre} {where};
            SELECT {tabla.Proyeccion()} FROM {tabla.Nombre} {where}
            ORDER BY nombre, {tabla.Id} OFFSET @Desde ROWS FETCH NEXT @Tamano ROWS ONLY;
            """;
        await using var conexion = conexiones.CreateConnection();
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            Termino = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            Desde = (long)(pagina - 1) * filasPorPagina,
            Tamano = filasPorPagina
        }, cancellationToken: ct));
        var total = await resultado.ReadSingleAsync<int>();
        var filas = (await resultado.ReadAsync<CatalogoRegistro>()).AsList();
        return new(filas, pagina, filasPorPagina, total, Math.Max(1, (int)Math.Ceiling(total / (double)filasPorPagina)));
    }

    public async Task<IReadOnlyList<CatalogoOpcion>> SelectAsync(CatalogoLiquidacion catalogo, CancellationToken ct)
    {
        var tabla = ObtenerTabla(catalogo);
        var etiqueta = tabla.TieneCodigo ? "CONCAT(codigo, ' - ', nombre)" : "nombre";
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<CatalogoOpcion>(new CommandDefinition(
            $"SELECT {tabla.Id} AS Value, {etiqueta} AS Label FROM {tabla.Nombre} WHERE estado = 1 ORDER BY nombre, {tabla.Id};",
            cancellationToken: ct))).AsList();
    }

    public async Task<CatalogoRegistro?> ObtenerAsync(CatalogoLiquidacion catalogo, int id, CancellationToken ct)
    {
        var tabla = ObtenerTabla(catalogo);
        await using var conexion = conexiones.CreateConnection();
        return await conexion.QuerySingleOrDefaultAsync<CatalogoRegistro>(new CommandDefinition(
            $"SELECT {tabla.Proyeccion()} FROM {tabla.Nombre} WHERE {tabla.Id} = @Id;", new { Id = id }, cancellationToken: ct));
    }

    public Task<CatalogoRegistro?> GuardarAsync(CatalogoLiquidacion catalogo, int? id, CatalogoCambio cambio, int usuario, CancellationToken ct)
    {
        var tabla = ObtenerTabla(catalogo);
        var columnas = new List<string> { "nombre", "descripcion" };
        if (tabla.TieneCodigo) columnas.Add("codigo");
        if (tabla.TieneTipo) columnas.Add("idTipoLiquidacion");
        if (tabla.TieneRequisitos) columnas.AddRange(["requiereCheque", "requiereReintegro"]);

        var asignaciones = string.Join(", ", columnas.Select(columna => $"{columna} = @{columna}"));
        var valores = string.Join(", ", columnas.Select(columna => $"@{columna}"));
        var campos = string.Join(", ", columnas);
        var auditoria = tabla.AuditaCambios ? ", modificadoPor = @Usuario, fechaModificado = SYSUTCDATETIME()" : "";
        var altaCampos = tabla.AuditaCambios ? ", creadoPor, fechaCreado" : "";
        var altaValores = tabla.AuditaCambios ? ", @Usuario, SYSUTCDATETIME()" : "";
        var sql = id.HasValue
            ? $"UPDATE {tabla.Nombre} SET {asignaciones}{auditoria} OUTPUT {tabla.Proyeccion("inserted.")} WHERE {tabla.Id} = @Id;"
            : $"INSERT {tabla.Nombre} ({campos}, estado{altaCampos}) OUTPUT {tabla.Proyeccion("inserted.")} VALUES ({valores}, 1{altaValores});";
        return EjecutarCambioAsync(sql, new
        {
            Id = id, Usuario = usuario, cambio.Nombre, cambio.Descripcion, cambio.Codigo, cambio.IdTipoLiquidacion,
            cambio.RequiereCheque, cambio.RequiereReintegro
        }, ct);
    }

    public Task<CatalogoRegistro?> ActualizarEstadoAsync(CatalogoLiquidacion catalogo, int id, int estado, int usuario, CancellationToken ct)
    {
        var tabla = ObtenerTabla(catalogo);
        var auditoria = tabla.AuditaCambios ? ", modificadoPor = @Usuario, fechaModificado = SYSUTCDATETIME()" : "";
        var sql = $"UPDATE {tabla.Nombre} SET estado = @Estado{auditoria} OUTPUT {tabla.Proyeccion("inserted.")} WHERE {tabla.Id} = @Id;";
        return EjecutarCambioAsync(sql, new { Id = id, Estado = estado == 1 ? 1 : 0, Usuario = usuario }, ct);
    }

    private async Task<CatalogoRegistro?> EjecutarCambioAsync(string sql, object parametros, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        try
        {
            return await conexion.QuerySingleOrDefaultAsync<CatalogoRegistro>(new CommandDefinition(sql, parametros, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new InvalidOperationException("Ya existe un registro con esos datos.", ex);
        }
        catch (SqlException ex) when (ex.Number == 547)
        {
            throw new InvalidOperationException("Revisa el tipo de liquidación y que los datos estén completos.", ex);
        }
    }

    private static TablaCatalogo ObtenerTabla(CatalogoLiquidacion catalogo) => catalogo switch
    {
        CatalogoLiquidacion.TiposLiquidacion => new("finanzas.TipoLiquidacion", "idTipoLiquidacion", true, false, true, true),
        CatalogoLiquidacion.Descripciones => new("finanzas.DescripcionLiquidacion", "idDescripcionLiquidacion", false, true, false, true),
        CatalogoLiquidacion.TiposDocumentoSat => new("finanzas.TipoDocumentoSat", "idTipoDocumentoSat", true, false, false, false),
        CatalogoLiquidacion.TiposDocumentoNoFiscal => new("finanzas.TipoDocumentoNoFiscal", "idTipoDocumentoNoFiscal", true, false, false, false),
        _ => throw new ArgumentOutOfRangeException(nameof(catalogo))
    };

    private sealed record TablaCatalogo(string Nombre, string Id, bool TieneCodigo, bool TieneTipo, bool TieneRequisitos, bool AuditaCambios)
    {
        public string Proyeccion(string prefijo = "")
        {
            string Columna(bool existe, string nombre, string tipo) => existe ? prefijo + nombre : $"CAST(NULL AS {tipo})";
            return $"""
                {prefijo}{Id} AS Id, {prefijo}nombre AS Nombre, {prefijo}descripcion AS Descripcion, CONVERT(int, {prefijo}estado) AS Estado,
                {Columna(TieneCodigo, "codigo", "varchar(50)")} AS Codigo, {Columna(TieneTipo, "idTipoLiquidacion", "int")} AS IdTipoLiquidacion,
                {Columna(TieneRequisitos, "requiereCheque", "bit")} AS RequiereCheque, {Columna(TieneRequisitos, "requiereReintegro", "bit")} AS RequiereReintegro
                """;
        }
    }
}
