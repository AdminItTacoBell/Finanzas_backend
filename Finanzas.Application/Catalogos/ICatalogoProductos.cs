namespace Finanzas.Application.Catalogos;

public sealed record ProductoCatalogo(int IdProducto, string Nombre, string? NickName, int Codigo,
    int? IdUnidadBase, bool ManejaInventario, bool Receta, bool EsVendible, int Estado, int IdPais, bool Modificador);

public sealed record ConsultaCatalogoProductos(int? IdPais = null, int Page = 1, int PageSize = 10, string? SearchTerm = null);
public sealed record PaginaCatalogoProductos(IReadOnlyList<ProductoCatalogo> Items, int Page, int PageSize, int TotalCount, int TotalPages);
public sealed record FiltroCatalogoProductos(int? IdPais = null, bool? Activo = null, int[]? IdsProducto = null);
public sealed record DatosCatalogoProducto(string Nombre, string? NickName, int Codigo, int? IdUnidadBase,
    bool ManejaInventario, bool Receta, bool EsVendible, int? IdPais, bool Modificador);
public sealed record EscrituraCatalogoProducto(DatosCatalogoProducto Producto, int? IdUsuario);
public sealed record EstadoCatalogoProducto(int Estado, int? IdPais, int? IdUsuario);
public sealed record ProductoImportado(int Plu, string Descripcion, string? NickName, string? Tipo);
public sealed record ImportacionCatalogoProductos(int IdPais, int? IdUsuario, ProductoImportado[] Productos);
public sealed record ResultadoImportacionProductos(int InsertedRecords, int SkippedRecords, IReadOnlyList<int> CodigosInsertados);

public interface ICatalogoProductos
{
    Task<PaginaCatalogoProductos> ListarAsync(ConsultaCatalogoProductos consulta, CancellationToken ct);
    Task<IReadOnlyList<ProductoCatalogo>> ConsultarAsync(FiltroCatalogoProductos filtro, CancellationToken ct);
    Task<ProductoCatalogo?> ObtenerAsync(int id, int? idPais, CancellationToken ct);
    Task<ProductoCatalogo> CrearAsync(EscrituraCatalogoProducto solicitud, CancellationToken ct);
    Task<ProductoCatalogo?> ActualizarAsync(int id, EscrituraCatalogoProducto solicitud, CancellationToken ct);
    Task<ProductoCatalogo?> CambiarEstadoAsync(int id, EstadoCatalogoProducto solicitud, CancellationToken ct);
    Task<ResultadoImportacionProductos> ImportarAsync(ImportacionCatalogoProductos solicitud, CancellationToken ct);
}
