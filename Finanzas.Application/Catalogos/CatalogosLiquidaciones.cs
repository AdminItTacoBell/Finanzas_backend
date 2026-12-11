using System.ComponentModel.DataAnnotations;

namespace Finanzas.Application.Catalogos;

public enum CatalogoLiquidacion { TiposLiquidacion, Descripciones, TiposDocumentoSat, TiposDocumentoNoFiscal }

public sealed record CatalogoPagina<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages);
public sealed record CatalogoOpcion(int Value, string Label);
public sealed record CatalogoRegistro(int Id, string Nombre, string? Descripcion, int Estado, string? Codigo,
    int? IdTipoLiquidacion, bool? RequiereCheque, bool? RequiereReintegro);

public sealed record CatalogoCambio(string Nombre, string? Descripcion, string? Codigo = null,
    int? IdTipoLiquidacion = null, bool? RequiereCheque = null, bool? RequiereReintegro = null);

public sealed record TipoLiquidacionItem(int IdTipoLiquidacion, string Codigo, string Nombre, string? Descripcion,
    bool RequiereCheque, bool RequiereReintegro, int Estado);
public sealed record DescripcionLiquidacionItem(int IdDescripcionLiquidacion, int IdTipoLiquidacion, string Nombre, string? Descripcion, int Estado);
public sealed record TipoDocumentoSatItem(int IdTipoDocumentoSat, string Codigo, string Nombre, string? Descripcion, int Estado);
public sealed record TipoDocumentoNoFiscalItem(int IdTipoDocumentoNoFiscal, string Codigo, string Nombre, string? Descripcion, int Estado);

public sealed record TipoLiquidacionCambio([Required, StringLength(50)] string Codigo, [Required, StringLength(120)] string Nombre,
    [StringLength(250)] string? Descripcion, bool RequiereCheque, bool RequiereReintegro);

public sealed record DescripcionLiquidacionCambio([Range(1, int.MaxValue)] int IdTipoLiquidacion,
    [Required, StringLength(150)] string Nombre, [StringLength(200)] string? Descripcion);

public sealed record TipoDocumentoSatCambio([Required, StringLength(10)] string Codigo,
    [Required, StringLength(100)] string Nombre, [StringLength(200)] string? Descripcion);

public sealed record TipoDocumentoNoFiscalCambio([Required, StringLength(30)] string Codigo,
    [Required, StringLength(100)] string Nombre, [StringLength(255)] string? Descripcion);

public interface ICatalogosLiquidaciones
{
    Task<CatalogoPagina<CatalogoRegistro>> ListarAsync(CatalogoLiquidacion catalogo, int page, int pageSize, string? search, CancellationToken ct);
    Task<IReadOnlyList<CatalogoOpcion>> SelectAsync(CatalogoLiquidacion catalogo, CancellationToken ct);
    Task<CatalogoRegistro?> ObtenerAsync(CatalogoLiquidacion catalogo, int id, CancellationToken ct);
    Task<CatalogoRegistro?> GuardarAsync(CatalogoLiquidacion catalogo, int? id, CatalogoCambio cambio, int usuario, CancellationToken ct);
    Task<CatalogoRegistro?> ActualizarEstadoAsync(CatalogoLiquidacion catalogo, int id, int estado, int usuario, CancellationToken ct);
}
