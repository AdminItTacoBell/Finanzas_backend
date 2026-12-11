using Finanzas.Api.Security;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Finanzas.Api.Controllers.Internal;

[ApiController]
[Authorize(AuthenticationSchemes = InternalApiKeyAuthenticationHandler.SchemeName)]
[Route("api/internal/finanzas/operacion")]
public sealed class OperacionFinanzasInternalController(IIndicadoresFinanzas indicadores) : ControllerBase
{
    [HttpGet("indicadores")]
    public async Task<ActionResult<ApiResponse<IndicadoresOperativosFinanzas>>> Indicadores(CancellationToken ct) =>
        Ok(ApiResponse<IndicadoresOperativosFinanzas>.Ok(await indicadores.ConsultarAsync(ct)));

    [HttpGet("recordatorios-revision")]
    public async Task<ActionResult<ApiResponse<IReadOnlyDictionary<string, int>>>> Recordatorios(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyDictionary<string, int>>.Ok(await indicadores.PendientesRecordatoriosAsync(ct)));
}
