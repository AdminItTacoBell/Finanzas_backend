using Finanzas.Application.Conciliacion;
using Microsoft.AspNetCore.Http.Features;

namespace Finanzas.Api.Controllers;

public static class DescargaExcelConciliacion
{
    public static async Task EnviarAsync(HttpContext context, Func<CancellationToken, Task<ConciliacionDescarga>> generar,
        TimeSpan intervalo, CancellationToken ct)
    {
        var response = context.Response;
        var boundary = "bc-" + Guid.NewGuid().ToString("N");
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        response.ContentType = $"multipart/form-data; boundary={boundary}";
        response.Headers.CacheControl = "private, no-store";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.WriteAsync($"--{boundary}\r\nContent-Disposition: form-data; name=\"progreso\"\r\n\r\n", ct);
        await response.Body.FlushAsync(ct);

        using var trabajo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var progreso = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var latidos = EscribirProgresoAsync();
        ConciliacionDescarga? archivo = null;
        string? error = null;
        try
        {
            try
            {
                archivo = await generar(trabajo.Token);
            }
            catch (Exception ex) when (!trabajo.IsCancellationRequested)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DescargaExcelConciliacion))
                    .LogError(ex, "Fallo de exportación Excel en {Ruta}. Solicitud {Solicitud}", context.Request.Path, context.TraceIdentifier);
                error = ex switch
                {
                    KeyNotFoundException => "El corte no está disponible para esta consulta.",
                    InvalidOperationException when ex.InnerException == null => ex.Message,
                    _ => "No se pudo generar el Excel. Intenta de nuevo o reduce el rango de fechas."
                };
            }
            finally
            {
                progreso.Cancel();
                await latidos;
            }

            if (archivo is null)
                await response.WriteAsync($"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"error\"\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n{error}", ct);
            else
            {
                await response.WriteAsync($"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"bytes\"\r\n\r\n{archivo.Contenido.Length}\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"archivo\"; filename=\"conciliacion.xlsx\"\r\nContent-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n", ct);
                await archivo.Contenido.CopyToAsync(response.Body, ct);
            }
            await response.WriteAsync($"\r\n--{boundary}--\r\n", ct);
        }
        finally
        {
            if (archivo is not null) await archivo.Contenido.DisposeAsync();
        }

        async Task EscribirProgresoAsync()
        {
            using var timer = new PeriodicTimer(intervalo);
            try
            {
                while (await timer.WaitForNextTickAsync(progreso.Token))
                {
                    await response.WriteAsync(".", ct);
                    await response.Body.FlushAsync(ct);
                }
            }
            catch (OperationCanceledException) when (progreso.IsCancellationRequested) { }
            catch
            {
                trabajo.Cancel();
                throw;
            }
        }
    }
}
