using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class FacturaSatDetalleSql(IFinanceDbConnectionFactory conexiones) : IFacturaSatDetalle
{
    public async Task<IReadOnlyList<FacturaSatDetalleItem>> ObtenerAsync(int idFacturaSat, CancellationToken ct)
    {
        const string sql = """
            SELECT idFacturaSatDetalle, numeroLinea, bienOServicio, COALESCE(cantidad, 0) AS cantidad, unidadMedida,
                descripcion, COALESCE(precioUnitario, 0) AS precioUnitario, COALESCE(precio, 0) AS precio,
                COALESCE(descuento, 0) AS descuento, COALESCE(totalLinea, 0) AS totalLinea
            FROM finanzas.FacturaSatDetalle
            WHERE idFacturaSat = @IdFacturaSat AND estado = 1
            ORDER BY numeroLinea;

            SELECT i.idFacturaSatDetalle, i.nombreCorto, i.codigoUnidadGravable,
                COALESCE(i.montoGravable, 0) AS montoGravable, COALESCE(i.montoImpuesto, 0) AS montoImpuesto
            FROM finanzas.FacturaSatDetalleImpuesto i
            JOIN finanzas.FacturaSatDetalle d ON d.idFacturaSatDetalle = i.idFacturaSatDetalle
            WHERE d.idFacturaSat = @IdFacturaSat AND d.estado = 1 AND i.estado = 1
            ORDER BY i.idFacturaSatDetalleImpuesto;
            """;
        await using var conexion = conexiones.CreateConnection();
        using var lector = await conexion.QueryMultipleAsync(new CommandDefinition(
            sql, new { IdFacturaSat = idFacturaSat }, cancellationToken: ct));
        var detalles = (await lector.ReadAsync<DetalleSql>()).AsList();
        var impuestos = (await lector.ReadAsync<ImpuestoSql>()).ToLookup(fila => fila.IdFacturaSatDetalle,
            fila => new FacturaSatDetalleImpuesto(fila.NombreCorto, fila.CodigoUnidadGravable, fila.MontoGravable, fila.MontoImpuesto));
        return detalles.Select(fila => new FacturaSatDetalleItem(fila.IdFacturaSatDetalle, fila.NumeroLinea,
            fila.BienOServicio, fila.Cantidad, fila.UnidadMedida, fila.Descripcion, fila.PrecioUnitario, fila.Precio,
            fila.Descuento, fila.TotalLinea, impuestos[fila.IdFacturaSatDetalle].ToArray())).ToArray();
    }

    private sealed record DetalleSql(int IdFacturaSatDetalle, int NumeroLinea, string? BienOServicio,
        decimal Cantidad, string? UnidadMedida, string Descripcion, decimal PrecioUnitario, decimal Precio,
        decimal Descuento, decimal TotalLinea);

    private sealed record ImpuestoSql(int IdFacturaSatDetalle, string NombreCorto, string? CodigoUnidadGravable,
        decimal MontoGravable, decimal MontoImpuesto);
}
