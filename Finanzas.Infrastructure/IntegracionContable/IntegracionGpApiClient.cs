using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.IntegracionContable;

internal sealed class IntegracionGpApiClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<IntegracionGpApiClient> _logger;

    public IntegracionGpApiClient(
        HttpClient httpClient,
        ILogger<IntegracionGpApiClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<IntegracionGpPreviewSoapResponse> PreviewSoapAsync(
        IntegracionGpCrearMovimientoRequest request,
        CancellationToken cancellationToken)
    {
        return await PostAsync<IntegracionGpPreviewSoapResponse>(
            "/api/gp/movimientos-contables/preview-soap",
            request,
            cancellationToken);
    }

    public async Task<IntegracionGpCrearMovimientoResponse> EnviarMovimientoAsync(
        IntegracionGpCrearMovimientoRequest request,
        CancellationToken cancellationToken)
    {
        return await PostAsync<IntegracionGpCrearMovimientoResponse>(
            "/api/gp/movimientos-contables",
            request,
            cancellationToken);
    }

    private async Task<TResponse> PostAsync<TResponse>(
        string path,
        object body,
        CancellationToken cancellationToken)
    {
        if (_httpClient.BaseAddress is null)
            throw new InvalidOperationException("La integración con GP aún no está configurada en Finanzas.");

        using var response = await _httpClient.PostAsJsonAsync(path, body, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var message = TryExtractMessage(responseBody) ??
                $"La integracion con GP devolvio estatus {(int)response.StatusCode}.";

            _logger.LogError(
                "IntegracionGP.Api falló en {Path}. Status: {StatusCode}.",
                path,
                (int)response.StatusCode);

            throw new HttpRequestException(message, null, response.StatusCode);
        }

        var payload = await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken: cancellationToken);
        return payload ?? throw new InvalidOperationException("IntegracionGP.Api devolvio una respuesta vacia.");
    }

    private static string? TryExtractMessage(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            var parsed = System.Text.Json.JsonDocument.Parse(responseBody);
            return parsed.RootElement.TryGetProperty("message", out var messageElement)
                ? messageElement.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }
}

internal sealed record IntegracionGpMovimientoLineaRequest(
    string NumeroCuenta,
    decimal MontoDebito,
    decimal MontoCredito,
    string? Descripcion);

internal sealed record IntegracionGpCrearMovimientoRequest(
    string NumeroLote,
    DateOnly FechaTransaccion,
    string Referencia,
    string? OrigenIntegracion,
    IReadOnlyList<IntegracionGpMovimientoLineaRequest> Lineas);

internal sealed record IntegracionGpCrearMovimientoResponse(
    bool Exitoso,
    string CorrelationId,
    string NumeroLote,
    string CodigoResultado,
    string Mensaje,
    string? DetalleResultado,
    DateTime FechaProcesamientoUtc,
    string? RespuestaCruda);

internal sealed record IntegracionGpPreviewSoapResponse(
    string CorrelationId,
    string NumeroLote,
    string SoapEnvelope);
