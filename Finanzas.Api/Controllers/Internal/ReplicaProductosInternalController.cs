using Finanzas.Api.Security;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/productos")]
public sealed class ReplicaProductosInternalController(IReplicaProductos replica) : ControllerBase
{
    [HttpPost("sincronizar")]
    public async Task<ActionResult<ApiResponse<ResultadoReplicaProductos>>> Sincronizar(
        SolicitudReplicaProductos solicitud, CancellationToken ct)
    {
        if (solicitud.IdsProducto is { } ids && (ids.Length > 2000 || ids.Any(id => id <= 0)))
            return BadRequest(ApiResponse<ResultadoReplicaProductos>.Fail("Los identificadores del catálogo deben ser positivos."));

        return Ok(ApiResponse<ResultadoReplicaProductos>.Ok(await replica.SincronizarAsync(solicitud.IdsProducto, ct)));
    }
}
