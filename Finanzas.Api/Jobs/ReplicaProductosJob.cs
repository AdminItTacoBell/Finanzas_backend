using Finanzas.Application.Catalogos;

namespace Finanzas.Api.Jobs;

internal sealed class ReplicaProductosJob(IServiceScopeFactory scopes, ILogger<ReplicaProductosJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var demora = TimeSpan.FromDays(1);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var replica = scope.ServiceProvider.GetRequiredService<IReplicaProductos>();
                await replica.SincronizarAsync(null, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                demora = TimeSpan.FromMinutes(5);
                logger.LogWarning(ex, "Falló el cotejo del catálogo de productos de Finanzas. Se reintentará en cinco minutos.");
            }

            await Task.Delay(demora, ct);
        }
    }
}
