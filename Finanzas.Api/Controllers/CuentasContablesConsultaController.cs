using System.Security.Claims;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/finanzas/cuentas-contables")]
public sealed class CuentasContablesConsultaController(ICuentasContables cuentas) : ControllerBase
{
    internal const string Ver = "finanzas.cuentas-contables.ver";
    internal const string Crear = "finanzas.cuentas-contables.crear";
    internal const string Editar = "finanzas.cuentas-contables.editar";
    internal const string Estado = "finanzas.cuentas-contables.estado";
    internal const string SeleccionarReferencias = "SeleccionarReferenciasCuentasContables";

    [HttpGet]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Listado([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        [FromQuery] int? idUbicacion = null, [FromQuery] string? search = null, [FromQuery] string? tipoDestino = null,
        CancellationToken ct = default)
    {
        var items = await cuentas.ListarAsync(Math.Max(1, page), pageSize < 1 ? 10 : Math.Min(100, pageSize),
            idUbicacion, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), tipoDestino?.Trim().ToUpperInvariant(), ct);
        return Ok(ApiResponse<CatalogoPagina<CuentaContableItem>>.Ok(items));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Detalle(int id, CancellationToken ct)
    {
        var cuenta = await cuentas.ObtenerAsync(id, ct);
        return cuenta is null
            ? NotFound(ApiResponse<CuentaContableItem>.Fail("La cuenta contable no existe."))
            : Ok(ApiResponse<CuentaContableItem>.Ok(cuenta));
    }

    [HttpGet("select")]
    [Authorize(Policy = Ver)]
    public async Task<ActionResult> Cuentas(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<CatalogoOpcion>>.Ok(await cuentas.SeleccionarCuentasAsync(ct)));

    [HttpGet("ubicaciones/select")]
    [HttpGet("ubicaciones-restaurante/select")]
    [Authorize(Policy = SeleccionarReferencias)]
    public async Task<ActionResult> Ubicaciones([FromQuery] string destino = "RESTAURANTE", CancellationToken ct = default) =>
        Ok(ApiResponse<IReadOnlyList<CatalogoOpcion>>.Ok(await cuentas.SeleccionarUbicacionesAsync(destino, ct)));

    [HttpGet("tipos-gasto/select")]
    [Authorize(Policy = SeleccionarReferencias)]
    public async Task<ActionResult> TiposGasto([FromQuery] string destino = "OFICINA", CancellationToken ct = default) =>
        Ok(ApiResponse<IReadOnlyList<CatalogoOpcion>>.Ok(await cuentas.SeleccionarTiposGastoAsync(destino, ct)));

    [HttpGet("departamentos/select")]
    [Authorize(Policy = SeleccionarReferencias)]
    public async Task<ActionResult> Departamentos(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<CatalogoOpcion>>.Ok(await cuentas.SeleccionarDepartamentosAsync(ct)));

    [HttpPost]
    [Authorize(Policy = Crear)]
    public Task<ActionResult> Registrar(CuentaContableCambio cambio, CancellationToken ct) =>
        EjecutarCambioAsync(actor => cuentas.GuardarAsync(null, cambio, actor, ct), "Registro creado correctamente.");

    [HttpPut("{id:int}")]
    [Authorize(Policy = Editar)]
    public Task<ActionResult> Actualizar(int id, CuentaContableCambio cambio, CancellationToken ct) =>
        EjecutarCambioAsync(actor => cuentas.GuardarAsync(id, cambio, actor, ct), "Registro actualizado correctamente.");

    [HttpPatch("{id:int}/estado")]
    [Authorize(Policy = Estado)]
    public Task<ActionResult> CambiarEstado(int id, CambioEstadoCuentaContable cambio, CancellationToken ct) =>
        EjecutarCambioAsync(actor => cuentas.CambiarEstadoAsync(id, cambio.Estado, actor, ct), "Estado actualizado correctamente.");

    [HttpPost("importacion")]
    [Authorize(Policy = Crear)]
    [Authorize(Policy = Editar)]
    public async Task<ActionResult> Importar(ImportarCuentasContables solicitud, CancellationToken ct)
    {
        var actor = Actor();
        if (actor is null) return Unauthorized(ApiResponse<object>.Fail("La sesión no es válida."));
        try
        {
            return Ok(ApiResponse<CuentaContableImportacion>.Ok(await cuentas.ImportarAsync(solicitud.Filas, actor, ct),
                "Importación procesada correctamente."));
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(ApiResponse<CuentaContableImportacion>.Fail(error.Message));
        }
    }

    private async Task<ActionResult> EjecutarCambioAsync(Func<ContextoOperacion, Task<CuentaContableItem?>> accion, string mensaje)
    {
        var actor = Actor();
        if (actor is null) return Unauthorized(ApiResponse<object>.Fail("La sesión no es válida."));
        try
        {
            var cuenta = await accion(actor);
            return cuenta is null ? NotFound(ApiResponse<CuentaContableItem>.Fail("La cuenta contable no existe."))
                : Ok(ApiResponse<CuentaContableItem>.Ok(cuenta, mensaje));
        }
        catch (InvalidOperationException error)
        {
            return BadRequest(ApiResponse<CuentaContableItem>.Fail(error.Message));
        }
    }

    private ContextoOperacion? Actor() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var usuario)
            ? new(usuario, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.TraceIdentifier) : null;

    public sealed record CambioEstadoCuentaContable(int Estado);
    public sealed record ImportarCuentasContables(IReadOnlyList<CuentaContableFilaImportacion>? Filas);
}
