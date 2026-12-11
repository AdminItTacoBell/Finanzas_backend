using Finanzas.Application.Conciliacion;
using Microsoft.Extensions.Options;

namespace Finanzas.Api.Jobs;

internal sealed class ConciliacionJob(IServiceScopeFactory scopes, IOptions<ConciliacionPreparacionOptions> opciones,
    ILogger<ConciliacionJob> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(
        ProcesarAsync("recepción", (trabajo, token) => trabajo.ProcesarSiguienteArchivoAsync(token), 5, ct),
        ProcesarAsync("preparación y cruce", PrepararYCruzarAsync, 30, ct));

    private async Task<bool> PrepararYCruzarAsync(IConciliacionProcesamiento trabajo, CancellationToken ct)
    {
        var procesado = opciones.Value.PreparacionHabilitada && await trabajo.PrepararSiguienteCorteAsync(ct);
        if (opciones.Value.MotorHabilitado) procesado |= await trabajo.CruzarSiguienteCorteAsync(ct);
        return procesado;
    }

    private async Task ProcesarAsync(string etapa, Func<IConciliacionProcesamiento, CancellationToken, Task<bool>> procesar,
        int esperaSegundos, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var demora = esperaSegundos;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var trabajo = scope.ServiceProvider.GetRequiredService<IConciliacionProcesamiento>();
                if (await procesar(trabajo, ct)) demora = 1;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Cola de Conciliación no disponible en {Etapa}: {Tipo}.", etapa, ex.GetBaseException().GetType().Name);
                demora = 30;
            }
            await Task.Delay(TimeSpan.FromSeconds(demora), ct);
        }
    }
}
