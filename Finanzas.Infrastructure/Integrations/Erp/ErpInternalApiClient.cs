using System.Net;
using System.Net.Http.Json;
using Finanzas.Application.Common;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Integrations.Erp;

/// <summary>
/// Transporte base para contratos internos de Administracion. Los adaptadores
/// financieros concretos deben envolverlo; nunca se conecta al RDS del ERP.
/// </summary>
public sealed class ErpInternalApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ErpInternalApiClient> _logger;

    public ErpInternalApiClient(
        IHttpClientFactory httpClientFactory,
        ILogger<ErpInternalApiClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public Task<T?> GetAsync<T>(string relativePath, CancellationToken cancellationToken) where T : class =>
        SendAsync<T>(new HttpRequestMessage(HttpMethod.Get, relativePath), cancellationToken);

    public Task<T?> PostAsync<T>(string relativePath, object data, CancellationToken cancellationToken) where T : class =>
        SendAsync<T>(new HttpRequestMessage(HttpMethod.Post, relativePath) { Content = JsonContent.Create(data) }, cancellationToken);

    public Task<T?> NotificarAsync<T>(string relativePath, object data, CancellationToken cancellationToken) where T : class =>
        SendAsync<T>(new HttpRequestMessage(HttpMethod.Post, relativePath) { Content = JsonContent.Create(data) },
            cancellationToken, ErpHttpClientNames.InternalNotifications);

    private async Task<T?> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken,
        string cliente = ErpHttpClientNames.InternalCatalogs) where T : class
    {
        using var requestLifetime = request;
        var relativePath = request.RequestUri?.OriginalString;
        try
        {
            using var response = await _httpClientFactory
                .CreateClient(cliente)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "ERP respondio HTTP {StatusCode} para {Path}.",
                    (int)response.StatusCode,
                    relativePath);
                throw new ExternalServiceUnavailableException(
                    "Administracion no esta disponible temporalmente.");
            }

            var envelope = await response.Content.ReadFromJsonAsync<ErpEnvelope<T>>(
                cancellationToken: cancellationToken);
            return envelope is { Success: true } ? envelope.Data : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ExternalServiceUnavailableException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "No se pudo consultar {Path} en el ERP.", relativePath);
            throw new ExternalServiceUnavailableException(
                "Administracion no esta disponible temporalmente.", exception);
        }
    }

    private sealed record ErpEnvelope<TData>(bool Success, string Message, TData? Data);
}

