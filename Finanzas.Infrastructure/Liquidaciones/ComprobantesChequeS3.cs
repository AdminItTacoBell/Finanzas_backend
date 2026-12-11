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
    internal async Task<string> SubirAsync(int idCheque, string nombreArchivo, byte[] contenido, CancellationToken ct)
    {
        var bucket = ObtenerBucket();
        var extension = Path.GetExtension(nombreArchivo).ToLowerInvariant();
        var llave = FormattableString.Invariant($"{PrefijoBase()}liquidaciones/viaticos-bodega/cierre-cheque/{idCheque}/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}{extension}");
        using var flujo = new MemoryStream(contenido, writable: false);
        try
        {
            using var cliente = CrearCliente();
            await cliente.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket, Key = llave, InputStream = flujo,
                ContentType = extension == ".png" ? "image/png" : "image/jpeg"
            }, ct);
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException)
        {
            throw new ExternalServiceUnavailableException("No se pudo guardar el comprobante de cierre. Intenta nuevamente.", ex);
        }
        return $"s3://{bucket}/{llave}";
    }

    internal ComprobanteCierreCheque? Firmar(string? ruta, int idCheque, CancellationToken ct)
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

        var prefijo = PrefijoBase();
        if (!string.Equals(bucket, ObtenerBucket(), StringComparison.Ordinal) ||
            !llave.StartsWith(prefijo, StringComparison.Ordinal) || !EsComprobanteDelCheque(llave[prefijo.Length..], idCheque))
            return null;

        var minutos = int.TryParse(configuracion["S3Storage:PresignedUrlExpirationMinutes"], out var valor) && valor > 0
            ? valor : 30;
        var expiracion = DateTimeOffset.UtcNow.AddMinutes(minutos);
        try
        {
            using var cliente = CrearCliente();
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

    private string ObtenerBucket() => configuracion["S3Storage:BucketName"]?.Trim() is { Length: > 0 } bucket
        ? bucket : throw new ExternalServiceUnavailableException("El almacenamiento de comprobantes de cheques aún no está configurado.");

    private string PrefijoBase()
    {
        var carpeta = configuracion["S3Storage:BaseFolder"]?.Trim().Replace('\\', '/').Trim('/');
        return string.IsNullOrEmpty(carpeta) ? string.Empty : carpeta + "/";
    }

    private AmazonS3Client CrearCliente()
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
    }

    private static bool EsComprobanteDelCheque(string llave, int idCheque)
    {
        const string carpetaCierres = "finanzas/viaticos-bodega/cierres-cheque/";
        if (llave.StartsWith(carpetaCierres, StringComparison.Ordinal))
            return EsArchivo(llave[carpetaCierres.Length..]);

        var carpetaOriginal = FormattableString.Invariant($"liquidaciones/viaticos-bodega/cierre-cheque/{idCheque}/");
        if (!llave.StartsWith(carpetaOriginal, StringComparison.Ordinal))
            return false;

        var partes = llave[carpetaOriginal.Length..].Split('/');
        return partes.Length == 3 && partes[0].Length == 4 && partes[0].All(char.IsAsciiDigit)
            && partes[1].Length == 2 && partes[1].All(char.IsAsciiDigit)
            && int.TryParse(partes[1], out var mes) && mes is >= 1 and <= 12 && EsArchivo(partes[2]);
    }

    private static bool EsArchivo(string nombre) =>
        nombre.Length > 0 && nombre is not ("." or "..") && !nombre.Contains('/') && !nombre.Contains('\\');
}
