using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;

namespace Finanzas.Infrastructure.Catalogos;

internal sealed class CatalogoProductosSql(IFinanceDbConnectionFactory conexiones) : ICatalogoProductos
{
    private const string Columnas = """
        idProducto, nombre, nickName, codigo, idUnidadBase, manejaInventario, Receta, esVendible, estado, idPais, modificador
        """;
    private const string FiltroPais = "(@IdPais IS NULL OR idPais = @IdPais)";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PaginaCatalogoProductos> ListarAsync(ConsultaCatalogoProductos consulta, CancellationToken ct)
    {
        const string filtro = FiltroPais + """
             AND (@Buscar IS NULL OR CHARINDEX(@Buscar, nombre) > 0 OR CHARINDEX(@Buscar, nickName) > 0
                 OR CHARINDEX(@Buscar, CONVERT(varchar(12), codigo)) > 0)
            """;
        var pagina = Math.Max(1, consulta.Page);
        var tamano = consulta.PageSize < 1 ? 10 : Math.Min(consulta.PageSize, 100);
        var datos = new { consulta.IdPais, Buscar = string.IsNullOrWhiteSpace(consulta.SearchTerm) ? null : consulta.SearchTerm.Trim(),
            Desplazamiento = (long)(pagina - 1) * tamano, Tamano = tamano };
        await using var conexion = conexiones.CreateConnection();
        using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT COUNT(*) FROM administracion.Producto WHERE {filtro};
            SELECT {Columnas} FROM administracion.Producto WHERE {filtro}
            ORDER BY fechaCreado DESC, idProducto DESC OFFSET @Desplazamiento ROWS FETCH NEXT @Tamano ROWS ONLY;
            """, datos, cancellationToken: ct));
        var total = await resultados.ReadSingleAsync<int>();
        return new((await resultados.ReadAsync<ProductoCatalogo>()).AsList(), pagina, tamano, total,
            Math.Max(1, (int)Math.Ceiling((double)total / tamano)));
    }

    public async Task<IReadOnlyList<ProductoCatalogo>> ConsultarAsync(FiltroCatalogoProductos filtro, CancellationToken ct)
    {
        if (filtro.IdsProducto is { Length: 0 })
            return [];
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<ProductoCatalogo>(new CommandDefinition($"""
            SELECT {Columnas} FROM administracion.Producto WHERE {FiltroPais}
              AND (@Estado IS NULL OR estado = @Estado)
              AND (@Ids IS NULL OR idProducto IN (SELECT CONVERT(int, value) FROM OPENJSON(@Ids)))
            ORDER BY codigo, idProducto;
            """, new { filtro.IdPais, Estado = filtro.Activo.HasValue ? (filtro.Activo.Value ? 1 : 0) : (int?)null,
                Ids = filtro.IdsProducto is null ? null : JsonSerializer.Serialize(filtro.IdsProducto) }, cancellationToken: ct))).AsList();
    }

    public async Task<ProductoCatalogo?> ObtenerAsync(int id, int? idPais, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        return await conexion.QuerySingleOrDefaultAsync<ProductoCatalogo>(new CommandDefinition(
            $"SELECT {Columnas} FROM administracion.Producto WHERE idProducto=@Id AND {FiltroPais};",
            new { Id = id, IdPais = idPais }, cancellationToken: ct));
    }

    public async Task<ProductoCatalogo> CrearAsync(EscrituraCatalogoProducto solicitud, CancellationToken ct)
    {
        var p = solicitud.Producto;
        return await GuardarAsync($"""
            INSERT administracion.Producto
                (nombre,nickName,codigo,idUnidadBase,manejaInventario,Receta,esVendible,modificador,idPais,creadoPor,fechaCreado,estado)
            OUTPUT {SalidaProducto()}
            VALUES (@Nombre,@NickName,@Codigo,@IdUnidadBase,@ManejaInventario,@Receta,@EsVendible,@Modificador,
                @IdPais,@IdUsuario,GETUTCDATE(),1);
            """, new { p.Nombre, p.NickName, p.Codigo, p.IdUnidadBase, p.ManejaInventario, p.Receta, p.EsVendible,
                p.Modificador, p.IdPais, solicitud.IdUsuario }, ct)
            ?? throw new InvalidOperationException("Finanzas no devolvió el producto creado.");
    }

    public Task<ProductoCatalogo?> ActualizarAsync(int id, EscrituraCatalogoProducto solicitud, CancellationToken ct)
    {
        var p = solicitud.Producto;
        return GuardarAsync($"""
            UPDATE administracion.Producto SET nombre=@Nombre,nickName=@NickName,codigo=@Codigo,
                idUnidadBase=@IdUnidadBase,manejaInventario=@ManejaInventario,Receta=@Receta,esVendible=@EsVendible,
                modificador=@Modificador,modificadoPor=@IdUsuario,fechaModificado=GETUTCDATE()
            OUTPUT {SalidaProducto()}
            WHERE idProducto=@Id AND {FiltroPais};
            """, new { Id = id, p.Nombre, p.NickName, p.Codigo, p.IdUnidadBase, p.ManejaInventario, p.Receta,
                p.EsVendible, p.Modificador, p.IdPais, solicitud.IdUsuario }, ct);
    }

    public Task<ProductoCatalogo?> CambiarEstadoAsync(int id, EstadoCatalogoProducto solicitud, CancellationToken ct) =>
        GuardarAsync($"""
            UPDATE administracion.Producto SET estado=@Estado,modificadoPor=@IdUsuario,fechaModificado=GETUTCDATE()
            OUTPUT {SalidaProducto()} WHERE idProducto=@Id AND {FiltroPais};
            """, new { Id = id, solicitud.Estado, solicitud.IdPais, solicitud.IdUsuario }, ct);

    public async Task<ResultadoImportacionProductos> ImportarAsync(ImportacionCatalogoProductos solicitud, CancellationToken ct)
    {
        var productos = solicitud.Productos.Where(p => p.Plu > 0 && !string.IsNullOrWhiteSpace(p.Descripcion))
            .DistinctBy(p => p.Plu)
            .Select(p => new
            {
                p.Plu,
                Descripcion = p.Descripcion.Trim(),
                NickName = string.IsNullOrWhiteSpace(p.NickName) ? null : p.NickName.Trim(),
                Receta = string.Equals(p.Tipo?.Trim(), "R", StringComparison.OrdinalIgnoreCase),
                Modificador = string.Equals(p.Tipo?.Trim(), "M", StringComparison.OrdinalIgnoreCase)
            }).ToArray();
        if (productos.Length == 0)
            return new(0, 0, []);

        await using var conexion = conexiones.CreateConnection();
        var insertados = (await conexion.QueryAsync<int>(new CommandDefinition("""
            INSERT administracion.Producto
                (nombre,nickName,codigo,idPais,Receta,modificador,esVendible,manejaInventario,creadoPor,fechaCreado,estado)
            OUTPUT inserted.codigo
            SELECT p.descripcion,p.nickName,p.plu,@IdPais,p.receta,p.modificador,1,0,@IdUsuario,GETUTCDATE(),1
            FROM OPENJSON(@Productos) WITH (plu int, descripcion varchar(150), nickName varchar(150), receta bit, modificador bit) p
            WHERE NOT EXISTS (
                SELECT 1 FROM administracion.Producto x WITH (UPDLOCK,HOLDLOCK)
                WHERE x.idPais=@IdPais AND x.codigo=p.plu
            );
            """, new { solicitud.IdPais, solicitud.IdUsuario, Productos = JsonSerializer.Serialize(productos, Json) },
            cancellationToken: ct))).Order().ToArray();
        return new(insertados.Length, productos.Length - insertados.Length, insertados);
    }

    private static string SalidaProducto() =>
        string.Join(", ", Columnas.Split(',').Select(c => "inserted." + c.Trim()));

    private async Task<ProductoCatalogo?> GuardarAsync(string sql, object parametros, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        return await conexion.QuerySingleOrDefaultAsync<ProductoCatalogo>(new CommandDefinition(sql, parametros, cancellationToken: ct));
    }
}
