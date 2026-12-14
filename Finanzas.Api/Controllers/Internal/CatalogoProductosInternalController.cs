using Finanzas.Api.Security;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/productos")]
public sealed class CatalogoProductosInternalController(ICatalogoProductos catalogo) : ControllerBase
{
    [HttpPost("pagina")]
    public async Task<ApiResponse<PaginaCatalogoProductos>> Listar(ConsultaCatalogoProductos consulta, CancellationToken ct) =>
        ApiResponse<PaginaCatalogoProductos>.Ok(await catalogo.ListarAsync(consulta, ct));

    [HttpPost("catalogo")]
    public async Task<ApiResponse<IReadOnlyList<ProductoCatalogo>>> Consultar(FiltroCatalogoProductos filtro, CancellationToken ct) =>
        ApiResponse<IReadOnlyList<ProductoCatalogo>>.Ok(await catalogo.ConsultarAsync(filtro, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<ProductoCatalogo>>> Obtener(int id, [FromQuery] int? idPais, CancellationToken ct) =>
        Resultado(await catalogo.ObtenerAsync(id, idPais, ct));

    [HttpPost("crear")]
    public Task<ActionResult<ApiResponse<ProductoCatalogo>>> Crear(EscrituraCatalogoProducto solicitud, CancellationToken ct) =>
        GuardarAsync(solicitud, true, async () => await catalogo.CrearAsync(solicitud, ct));

    [HttpPost("{id:int}/actualizar")]
    public Task<ActionResult<ApiResponse<ProductoCatalogo>>> Actualizar(int id, EscrituraCatalogoProducto solicitud, CancellationToken ct) =>
        GuardarAsync(solicitud, false, () => catalogo.ActualizarAsync(id, solicitud, ct));

    [HttpPost("{id:int}/estado")]
    public async Task<ActionResult<ApiResponse<ProductoCatalogo>>> CambiarEstado(int id, EstadoCatalogoProducto solicitud, CancellationToken ct)
    {
        if (solicitud.Estado is not (0 or 1) || solicitud.IdPais is <= 0)
            return BadRequest(ApiResponse<ProductoCatalogo>.Fail("Indica un país y un estado válidos."));
        return Resultado(await catalogo.CambiarEstadoAsync(id, solicitud, ct));
    }

    [HttpPost("importar")]
    public async Task<ActionResult<ApiResponse<ResultadoImportacionProductos>>> Importar(ImportacionCatalogoProductos solicitud, CancellationToken ct)
    {
        if (solicitud.IdPais <= 0 || solicitud.Productos.Any(p => p is null || p.Descripcion?.Trim().Length > 150 ||
                p.NickName?.Trim().Length > 150))
            return BadRequest(ApiResponse<ResultadoImportacionProductos>.Fail("Revisa el país y la longitud de los nombres en el lote de productos."));
        try
        {
            return Ok(ApiResponse<ResultadoImportacionProductos>.Ok(await catalogo.ImportarAsync(solicitud, ct)));
        }
        catch (SqlException ex) when (ex.Number == 547)
        {
            return BadRequest(ApiResponse<ResultadoImportacionProductos>.Fail("El país del lote todavía no está disponible en Finanzas."));
        }
    }

    private async Task<ActionResult<ApiResponse<ProductoCatalogo>>> GuardarAsync(
        EscrituraCatalogoProducto solicitud, bool crear, Func<Task<ProductoCatalogo?>> guardar)
    {
        var producto = solicitud.Producto;
        if (string.IsNullOrWhiteSpace(producto.Nombre) || producto.Nombre.Length > 150 || producto.NickName?.Length > 150 ||
            producto.Codigo <= 0 || producto.IdPais is <= 0 || (crear && producto.IdPais is null))
        {
            return BadRequest(ApiResponse<ProductoCatalogo>.Fail("Indica un nombre, un PLU y un país válidos."));
        }

        try
        {
            return Resultado(await guardar());
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return BadRequest(ApiResponse<ProductoCatalogo>.Fail("Ya existe un producto con ese PLU en el país."));
        }
        catch (SqlException ex) when (ex.Number == 547)
        {
            return BadRequest(ApiResponse<ProductoCatalogo>.Fail("Revisa el país y las referencias del producto."));
        }
    }

    private ActionResult<ApiResponse<ProductoCatalogo>> Resultado(ProductoCatalogo? producto) =>
        producto is null ? NotFound() : Ok(ApiResponse<ProductoCatalogo>.Ok(producto));
}
