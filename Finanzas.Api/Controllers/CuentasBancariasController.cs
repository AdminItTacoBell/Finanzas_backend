using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/finanzas/liquidaciones/viaticos-oficina")]
public sealed class CuentasBancariasController(ICuentasBancarias cuentas, ContextoOperacion contexto) : ControllerBase
{
    internal const string Ver = "perfil.cuentas-bancarias.ver";
    internal const string Reintegros = "finanzas.liquidaciones.viaticos-oficina.reintegros";

    [HttpGet("cuentas-bancarias/bootstrap")]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Catalogos([FromQuery] int? idPais, CancellationToken ct) =>
        Ok(ApiResponse<CatalogosCuentaBancaria>.Ok(await cuentas.CatalogosAsync(idPais, ct)));

    [HttpGet("cuentas-bancarias")]
    [Authorize(Policy = Ver)]
    public async Task<IActionResult> Listar(CancellationToken ct) =>
        contexto.UsuarioId is int usuario
            ? Ok(ApiResponse<IReadOnlyList<CuentaBancaria>>.Ok(await cuentas.ListarAsync(usuario, ct)))
            : Unauthorized();

    [HttpGet("{id:int}/cuentas-bancarias-reintegro")]
    [Authorize(Policy = Reintegros)]
    public async Task<IActionResult> OpcionesReintegro(int id, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<OpcionCuentaBancaria>>.Ok(await cuentas.ParaReintegroAsync(id, ct)));

    [HttpPost("cuentas-bancarias")]
    [Authorize(Policy = Ver)]
    public Task<IActionResult> Crear(DatosCuentaBancaria datos, CancellationToken ct) =>
        CambiarAsync(async usuario => await cuentas.CrearAsync(usuario, datos, ct), "Cuenta bancaria creada correctamente.");

    [HttpPut("cuentas-bancarias/{id:int}")]
    [Authorize(Policy = Ver)]
    public Task<IActionResult> Editar(int id, DatosCuentaBancaria datos, CancellationToken ct) =>
        CambiarAsync(usuario => cuentas.EditarAsync(usuario, id, datos, ct), "Cuenta bancaria actualizada correctamente.");

    [HttpPatch("cuentas-bancarias/{id:int}/estado")]
    [Authorize(Policy = Ver)]
    public Task<IActionResult> CambiarEstado(int id, [FromQuery] bool estado, CancellationToken ct) =>
        CambiarAsync(usuario => cuentas.CambiarEstadoAsync(usuario, id, estado, ct), "Estado de la cuenta bancaria actualizado.");

    private async Task<IActionResult> CambiarAsync(Func<int, Task<CuentaBancaria?>> cambiar, string mensaje)
    {
        if (contexto.UsuarioId is not int usuario)
            return Unauthorized();
        try
        {
            var cuenta = await cambiar(usuario);
            return cuenta is null
                ? NotFound(ApiResponse<CuentaBancaria>.Fail("Cuenta bancaria no encontrada."))
                : Ok(ApiResponse<CuentaBancaria>.Ok(cuenta, mensaje));
        }
        catch (CuentaBancariaInvalidaException ex)
        {
            return BadRequest(ApiResponse<CuentaBancaria>.Fail(ex.Message));
        }
    }
}
