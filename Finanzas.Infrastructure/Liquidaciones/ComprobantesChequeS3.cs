using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Extensions.Configuration;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class ComprobantesChequeS3(IConfiguration configuracion)
{
    internal ComprobanteCierreCheque? Firmar(string? ruta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        const string esquema = "s3://";
        if (ruta is null || !ruta.StartsWith(esquema, StringComparison.OrdinalIgnoreCase))
            return null;
        var separador = ruta.IndexOf('/', esquema.Length);
        if (separador <= esquema.Length || separador == ruta.Length - 1)
            return null;

        var bucket = ruta[esquema.Length..separador].Trim();
        var llave = ruta[(separador + 1)..].Trim();
        if (llave.Length == 0)
            return null;

        var bucketConfigurado = configuracion["S3Storage:BucketName"]?.Trim();
        if (string.IsNullOrEmpty(bucketConfigurado))
            throw new ExternalServiceUnavailableException("El almacenamiento de comprobantes de cheques aún no está configurado.");

        const string carpetaComprobantes = "finanzas/viaticos-bodega/cierres-cheque/";
        var carpetaBase = configuracion["S3Storage:BaseFolder"]?.Trim().Replace('\\', '/').Trim('/');
        var prefijo = string.IsNullOrEmpty(carpetaBase) ? carpetaComprobantes : carpetaBase + "/" + carpetaComprobantes;
        if (!string.Equals(bucket, bucketConfigurado, StringComparison.Ordinal)
            || !llave.StartsWith(prefijo, StringComparison.Ordinal)
            || llave.Length == prefijo.Length || llave.AsSpan(prefijo.Length).Contains('/'))
            return null;

        var region = configuracion["S3Storage:Region"] ?? "us-east-1";
        var endpoint = configuracion["S3Storage:ServiceUrl"];
        var minutos = int.TryParse(configuracion["S3Storage:PresignedUrlExpirationMinutes"], out var valor) && valor > 0
            ? valor : 30;
        var expiracion = DateTimeOffset.UtcNow.AddMinutes(minutos);
        try
        {
            using var cliente = string.IsNullOrWhiteSpace(endpoint)
                ? new AmazonS3Client(RegionEndpoint.GetBySystemName(region))
                : new AmazonS3Client(new AmazonS3Config
                {
                    ServiceURL = endpoint,
                    AuthenticationRegion = region,
                    ForcePathStyle = bool.TryParse(configuracion["S3Storage:ForcePathStyle"], out var pathStyle) && pathStyle
                });
            var url = cliente.GetPreSignedURL(new GetPreSignedUrlRequest
            {
                BucketName = bucket,
                Key = llave,
                Expires = expiracion.UtcDateTime,
                Verb = HttpVerb.GET
            });
            return new ComprobanteCierreCheque(url, expiracion);
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException)
        {
            throw new ExternalServiceUnavailableException("No se pudo generar el enlace del comprobante. Intenta nuevamente.", ex);
        }
    }
}
