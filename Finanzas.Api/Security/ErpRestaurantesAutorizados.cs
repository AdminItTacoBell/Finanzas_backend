using System.Net.Http.Headers;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Api.Security;

public sealed class ErpRestaurantesAutorizados(IHttpClientFactory clientes)
{
    public async Task<int[]> ObtenerAsync(int? idPais, string autorizacion, CancellationToken ct,
        bool permitirSinPais = false, string modulo = "FINANZAS")
    {
        var tiendas = await ObtenerOpcionesAsync(idPais, autorizacion, ct, permitirSinPais, modulo);
        return tiendas.Select(tienda => tienda.Value).Distinct().ToArray();
    }

    internal async Task<OpcionRestaurante[]> ObtenerOpcionesAsync(int? idPais, string autorizacion, CancellationToken ct,
        bool permitirSinPais = false, string modulo = "FINANZAS")
    {
        if (idPais is <= 0 || (idPais is null && !permitirSinPais))
            return [];

        try
        {
            var ruta = $"api/finanzas/usuario-restaurante/restaurantes/select?modulo={Uri.EscapeDataString(modulo)}";
            if (idPais.HasValue)
                ruta += $"&idPais={idPais.Value}";
            using var solicitud = new HttpRequestMessage(HttpMethod.Get, ruta);
            solicitud.Headers.Authorization = AuthenticationHeaderValue.Parse(autorizacion);
            using var respuesta = await clientes.CreateClient(ErpHttpClientNames.Permissions)
                .SendAsync(solicitud, HttpCompletionOption.ResponseHeadersRead, ct);
            respuesta.EnsureSuccessStatusCode();

            var alcance = await respuesta.Content.ReadFromJsonAsync<AlcanceRespuesta>(cancellationToken: ct);
            if (alcance is not { Success: true, Data: { } tiendas })
                throw new ExternalServiceUnavailableException("Administración no devolvió el alcance de restaurantes.");

            return tiendas.Where(tienda => tienda.Value > 0).ToArray();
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
    internal sealed record OpcionRestaurante(int Value, string Label);
}
