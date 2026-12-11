using System.Security.Claims;
using Finanzas.Api.Security;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public abstract class CatalogoLiquidacionesController<TItem, TCambio>(
    ICatalogosLiquidaciones catalogos, IAuthorizationService autorizacion) : ControllerBase
{
    protected abstract CatalogoLiquidacion Catalogo { get; }
    protected abstract string Permiso { get; }
    protected virtual string[] PermisosSelect => [$"{Permiso}.ver"];
    protected abstract TItem Mapear(CatalogoRegistro registro);
    protected abstract CatalogoCambio Mapear(TCambio cambio);

    [HttpGet]
    public async Task<ActionResult<ApiResponse<CatalogoPagina<TItem>>>> Listar(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, CancellationToken ct = default)
    {
        if (await DenegadoAsync([$"{Permiso}.ver"]) is { } denegado) return denegado;
        var pagina = await catalogos.ListarAsync(Catalogo, page, pageSize, search, ct);
        return Ok(ApiResponse<CatalogoPagina<TItem>>.Ok(
            new(pagina.Items.Select(Mapear).ToArray(), pagina.Page, pagina.PageSize, pagina.TotalCount, pagina.TotalPages)));
    }

    [HttpGet("select")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CatalogoOpcion>>>> Select(CancellationToken ct)
    {
        if (await DenegadoAsync(PermisosSelect) is { } denegado) return denegado;
        return Ok(ApiResponse<IReadOnlyList<CatalogoOpcion>>.Ok(await catalogos.SelectAsync(Catalogo, ct)));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<TItem>>> Obtener(int id, CancellationToken ct)
    {
        if (await DenegadoAsync([$"{Permiso}.ver"]) is { } denegado) return denegado;
        return Resultado(await catalogos.ObtenerAsync(Catalogo, id, ct));
    }

    [HttpPost]
    public Task<ActionResult<ApiResponse<TItem>>> Crear(TCambio cambio, CancellationToken ct) =>
        GuardarAsync(null, cambio, "crear", ct);

    [HttpPut("{id:int}")]
    public Task<ActionResult<ApiResponse<TItem>>> Editar(int id, TCambio cambio, CancellationToken ct) =>
        GuardarAsync(id, cambio, "editar", ct);

    [HttpPatch("{id:int}/estado")]
    public async Task<ActionResult<ApiResponse<TItem>>> CambiarEstado(int id, CambioEstado cambio, CancellationToken ct)
    {
        if (await DenegadoAsync([$"{Permiso}.estado"]) is { } denegado) return denegado;
        return Resultado(await catalogos.ActualizarEstadoAsync(Catalogo, id, cambio.Estado, UsuarioId!.Value, ct));
    }

    private async Task<ActionResult<ApiResponse<TItem>>> GuardarAsync(int? id, TCambio cambio, string accion, CancellationToken ct)
    {
        if (await DenegadoAsync([$"{Permiso}.{accion}"]) is { } denegado) return denegado;
        try
        {
            return Resultado(await catalogos.GuardarAsync(Catalogo, id, Mapear(cambio), UsuarioId!.Value, ct));
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(ApiResponse<TItem>.Fail(error.Message));
        }
    }

    private ActionResult<ApiResponse<TItem>> Resultado(CatalogoRegistro? registro) =>
        registro is null
            ? NotFound(ApiResponse<TItem>.Fail("Registro no encontrado."))
            : Ok(ApiResponse<TItem>.Ok(Mapear(registro)));

    private int? UsuarioId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var id) ? id : null;

    private async Task<ActionResult?> DenegadoAsync(string[] permisos)
    {
        if (UsuarioId is null) return Unauthorized(ApiResponse<object>.Fail("La sesión no es válida."));
        var resultado = await autorizacion.AuthorizeAsync(User, resource: null, [new PermissionRequirement(permisos)]);
        return resultado.Succeeded ? null : Forbid();
    }

    public sealed record CambioEstado(int Estado);
}
