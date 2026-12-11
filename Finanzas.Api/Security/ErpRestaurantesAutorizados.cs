using System.Net.Http.Headers;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Api.Security;

public sealed class ErpRestaurantesAutorizados(IHttpClientFactory clientes)
{
    public async Task<int[]> ObtenerAsync(int? idPais, string autorizacion, CancellationToken ct)
    {
        if (idPais is null or <= 0)
            return [];

        try
        {
            using var solicitud = new HttpRequestMessage(HttpMethod.Get,
                $"api/finanzas/usuario-restaurante/restaurantes/select?modulo=FINANZAS&idPais={idPais}");
            solicitud.Headers.Authorization = AuthenticationHeaderValue.Parse(autorizacion);
            using var respuesta = await clientes.CreateClient(ErpHttpClientNames.Permissions)
                .SendAsync(solicitud, HttpCompletionOption.ResponseHeadersRead, ct);
            respuesta.EnsureSuccessStatusCode();

            var alcance = await respuesta.Content.ReadFromJsonAsync<AlcanceRespuesta>(cancellationToken: ct);
            if (alcance is not { Success: true, Data: { } tiendas })
                throw new ExternalServiceUnavailableException("Administración no devolvió el alcance de restaurantes.");

            return tiendas.Select(tienda => tienda.Value).Where(id => id > 0).Distinct().ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not ExternalServiceUnavailableException)
        {
            throw new ExternalServiceUnavailableException("No se pudo consultar el alcance de restaurantes.", ex);
        }
    }

    private sealed record AlcanceRespuesta(bool Success, OpcionRestaurante[]? Data);
    private sealed record OpcionRestaurante(int Value);
}
