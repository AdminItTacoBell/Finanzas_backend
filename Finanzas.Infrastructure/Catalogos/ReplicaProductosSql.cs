using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Infrastructure.Catalogos;

internal sealed class ReplicaProductosSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion)
    : IReplicaProductos
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ResultadoReplicaProductos> SincronizarAsync(int[]? idsProducto, CancellationToken ct)
    {
        if (idsProducto is { Length: 0 })
            return new(0, 0, 0);

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        // Usar el bloqueo antes de leer el ERP conserva el orden ante reintentos simultáneos.
        var bloqueo = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @resultado int;
            EXEC @resultado = sys.sp_getapplock @Resource=N'BellConnect.CatalogoProductos',
                @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
            SELECT @resultado;
            """, transaction: transaccion, cancellationToken: ct));
        if (bloqueo < 0)
            throw new ExternalServiceUnavailableException("El catálogo de productos se está sincronizando. Intenta de nuevo.");

        var ids = idsProducto?.Distinct().ToArray();
        var productos = await administracion.PostAsync<ProductoReferencia[]>("api/internal/finanzas/productos/catalogo",
            new SolicitudReplicaProductos(ids), ct);
        if (productos is not { Length: > 0 } || (ids is not null && !ids.ToHashSet().SetEquals(productos.Select(p => p.IdProducto))))
            throw new ExternalServiceUnavailableException("Administración no devolvió los productos solicitados.");

        var resultado = await conexion.QuerySingleAsync<ResultadoReplicaProductos>(new CommandDefinition(
            "finanzas.SincronizarCatalogoProductos", new { ProductosJson = JsonSerializer.Serialize(productos, Json) },
            transaction: transaccion, commandType: CommandType.StoredProcedure, cancellationToken: ct));
        await transaccion.CommitAsync(ct);
        return resultado;
    }

    private sealed record ProductoReferencia(int IdProducto, int IdPais, int Codigo, string Nombre, int Estado);
}
