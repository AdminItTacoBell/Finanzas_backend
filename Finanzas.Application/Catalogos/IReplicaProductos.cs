namespace Finanzas.Application.Catalogos;

public sealed record SolicitudReplicaProductos(int[]? IdsProducto = null);
public sealed record ResultadoReplicaProductos(int ProductosConsultados, int Insertados, int Actualizados);

public interface IReplicaProductos
{
    Task<ResultadoReplicaProductos> SincronizarAsync(int[]? idsProducto, CancellationToken ct);
}
