using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Finanzas.Application.Common;
using Microsoft.Extensions.Configuration;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed class OriginalesConciliacionS3(IConfiguration configuracion) : IDisposable
{
    private const int MaximoBytes = 20 * 1024 * 1024;
    private readonly Lazy<AmazonS3Client> _cliente = new(() =>
    {
        var region = configuracion["S3Storage:Region"] ?? "us-east-1";
        var endpoint = configuracion["S3Storage:ServiceUrl"];
        return string.IsNullOrWhiteSpace(endpoint)
            ? new AmazonS3Client(RegionEndpoint.GetBySystemName(region))
            : new AmazonS3Client(new AmazonS3Config
            {
                ServiceURL = endpoint,
                AuthenticationRegion = region,
                ForcePathStyle = bool.TryParse(configuracion["S3Storage:ForcePathStyle"], out var pathStyle) && pathStyle
            });
    });

    private string Bucket => configuracion["S3Storage:BucketName"]?.Trim() is { Length: > 0 } bucket
        ? bucket : throw new ExternalServiceUnavailableException("El almacenamiento de originales de Conciliación aún no está configurado.");

    private string Prefijo => string.Join("/", new[] { configuracion["S3Storage:BaseFolder"]?.Trim('/'), "finanzas/conciliacion" }
        .Where(segmento => !string.IsNullOrWhiteSpace(segmento)));

    internal async Task<string> SubirAsync(int pais, string carpeta, string nombre, byte[] contenido, CancellationToken ct)
    {
        var bucket = Bucket;
        var extension = Path.GetExtension(nombre).ToLowerInvariant();
        var llave = $"{Prefijo}/{pais}/{carpeta}/{Guid.NewGuid():N}/original{extension}";
        using var flujo = new MemoryStream(contenido, writable: false);
        try
        {
            await _cliente.Value.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket, Key = llave, InputStream = flujo,
                ContentType = extension == ".xls" ? "application/vnd.ms-excel" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            }, ct);
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException)
        {
            throw new ExternalServiceUnavailableException("No se pudo guardar el original de Conciliación. Intenta nuevamente.", ex);
        }
        return $"s3://{bucket}/{llave}";
    }

    internal async Task<byte[]> LeerAsync(string ruta, int longitud, CancellationToken ct)
    {
        if (longitud is <= 0 or > MaximoBytes) throw new InvalidDataException("Tamaño del original fuera del límite.");
        var llave = ObtenerLlave(ruta);
        using var objeto = await _cliente.Value.GetObjectAsync(Bucket, llave, ct);
        if (objeto.ContentLength != longitud) throw new InvalidDataException("Tamaño del original distinto al registrado.");
        var bytes = new byte[longitud];
        await objeto.ResponseStream.ReadExactlyAsync(bytes, ct);
        return bytes;
    }

    internal Task EliminarAsync(string ruta, CancellationToken ct) =>
        _cliente.Value.DeleteObjectAsync(Bucket, ObtenerLlave(ruta), ct);

    private string ObtenerLlave(string ruta)
    {
        var inicio = $"s3://{Bucket}/";
        if (!ruta.StartsWith(inicio, StringComparison.Ordinal)
            || !ruta.AsSpan(inicio.Length).StartsWith(Prefijo + "/", StringComparison.Ordinal))
            throw new InvalidDataException("La ruta del original no pertenece al almacenamiento de Conciliación.");
        return ruta[inicio.Length..];
    }

    public void Dispose()
    {
        if (_cliente.IsValueCreated) _cliente.Value.Dispose();
    }
}
