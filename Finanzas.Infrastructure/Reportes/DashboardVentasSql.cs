using System.Data;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed class DashboardVentasSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion,
    ICatalogoProductos productos) : IDashboardVentas
{
    public async Task<ReporteVentasUltimaFechaResponse> GetUltimaFechaVentasAsync(IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken)
    {
        if (idsRestaurante.Count == 0)
            return new((DateTime?)null);

        await using var connection = conexiones.CreateConnection();
        const string sql = """
            SELECT MAX(f.fecha) FROM finanzas.Factura f
            WHERE f.estado = 1 AND EXISTS (SELECT 1 FROM STRING_SPLIT(@alcance, ',') ids
                                           WHERE TRY_CONVERT(int, ids.value) = f.idRestaurante);
            """;
        var fecha = await connection.ExecuteScalarAsync<DateTime?>(new CommandDefinition(sql,
            new { alcance = string.Join(',', idsRestaurante) }, commandTimeout: 120, cancellationToken: cancellationToken));
        return new(fecha?.Date);
    }

    public async Task<DashboardFinanzasResponse> GetDashboardAsync(DateTime fechaInicio, DateTime fechaFin, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken, bool incluirProductos)
    {
        var normalizedStartDate = fechaInicio.Date;
        var normalizedEndDate = fechaFin.Date;
        var referencias = await ReferenciasAsync(incluirProductos, cancellationToken);
        await using var connection = conexiones.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "finanzas.GetDashboardFinanzasApi";
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 120;
        command.Parameters.Add(referencias);

        if (!incluirProductos)
            command.Parameters.Add(new SqlParameter("@vista", SqlDbType.VarChar, 10) { Value = "VENTAS" });

        foreach (var parameter in ParametrosRango(normalizedStartDate, normalizedEndDate, idsRestaurante))
        {
            command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var totalTiendas = 0;
        var totalTransacciones = 0;
        var ventaTotal = 0m;
        var ticketPromedio = 0m;
        var ventaTotalDiaActual = 0m;
        var ventaTotalMesActual = 0m;
        var ventaTotalAnioActual = 0m;
        var ventasPorDia = new List<DashboardVentaDiariaResponse>();
        var ventasPorRestaurante = new List<DashboardVentaRestauranteResponse>();
        var topTiendas = new List<DashboardTopTiendaResponse>();
        var productosMasVendidos = new List<DashboardTopProductoResponse>();

        while (await reader.ReadAsync(cancellationToken))
        {
            totalTiendas = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTiendas")));
            totalTransacciones = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones")));
            ventaTotal = reader.GetDecimal(reader.GetOrdinal("ventaTotal"));
            ticketPromedio = reader.GetDecimal(reader.GetOrdinal("ticketPromedio"));
            ventaTotalDiaActual = reader.GetDecimal(reader.GetOrdinal("ventaTotalDiaActual"));
            ventaTotalMesActual = reader.GetDecimal(reader.GetOrdinal("ventaTotalMesActual"));
            ventaTotalAnioActual = reader.GetDecimal(reader.GetOrdinal("ventaTotalAnioActual"));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ventasPorDia.Add(new DashboardVentaDiariaResponse(
                reader.GetDateTime(reader.GetOrdinal("fecha")),
                Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones"))),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ventasPorRestaurante.Add(new DashboardVentaRestauranteResponse(
                reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones"))),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            topTiendas.Add(new DashboardTopTiendaResponse(
                reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones"))),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal"))));
        }

        if (incluirProductos && await reader.NextResultAsync(cancellationToken))
            productosMasVendidos = await LeerProductosAsync(reader, cancellationToken);

        return new DashboardFinanzasResponse(
            normalizedStartDate,
            normalizedEndDate,
            totalTiendas,
            totalTransacciones,
            ventaTotal,
            ticketPromedio,
            ventaTotalDiaActual,
            ventaTotalMesActual,
            ventaTotalAnioActual,
            ventasPorDia,
            ventasPorRestaurante,
            topTiendas,
            productosMasVendidos);
    }

    public async Task<IReadOnlyList<DashboardTopProductoResponse>> GetDashboardProductosAsync(DateTime fechaInicio, DateTime fechaFin, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        var referencias = await ReferenciasAsync(incluirProductos: true, cancellationToken);
        await using var connection = conexiones.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "finanzas.GetDashboardFinanzasApi";
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 120;
        command.Parameters.Add(referencias);
        foreach (var parameter in ParametrosRango(fechaInicio.Date, fechaFin.Date, idsRestaurante))
            command.Parameters.Add(parameter);
        command.Parameters.Add(new SqlParameter("@vista", SqlDbType.VarChar, 10) { Value = "PRODUCTOS" });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await LeerProductosAsync(reader, cancellationToken);
    }

    private static async Task<List<DashboardTopProductoResponse>> LeerProductosAsync(System.Data.Common.DbDataReader reader, CancellationToken cancellationToken)
    {
        var productosMasVendidos = new List<DashboardTopProductoResponse>();
        while (await reader.ReadAsync(cancellationToken))
        {
            productosMasVendidos.Add(new DashboardTopProductoResponse(
                reader.GetInt32(reader.GetOrdinal("idProducto")),
                reader.GetInt32(reader.GetOrdinal("codigoProducto")),
                reader.GetString(reader.GetOrdinal("nombreProducto")),
                Convert.ToInt32(reader.GetValue(reader.GetOrdinal("cantidad"))),
                reader.GetDecimal(reader.GetOrdinal("montoTotal"))));
        }
        return productosMasVendidos;
    }

    public async Task<DashboardTiempoRealResponse> GetDashboardTiempoRealAsync(DateTime businessDayActual, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        var inicioMesActual = new DateTime(businessDayActual.Year, businessDayActual.Month, 1);
        var referencias = await ReferenciasAsync(incluirProductos: false, cancellationToken);
        await using var connection = conexiones.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "finanzas.GetDashboardFinanzasTiempoRealApi";
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 120;
        command.Parameters.Add(referencias);
        command.Parameters.Add(new SqlParameter("@fechaOperacion", SqlDbType.Date) { Value = businessDayActual });
        command.Parameters.Add(new SqlParameter("@idsRestaurante", SqlDbType.NVarChar, -1)
        {
            Value = string.Join(',', idsRestaurante),
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var ventaTotalDiaActual = 0m;
        var ventaTotalMesActual = 0m;
        var totalTransacciones = 0;

        if (await reader.ReadAsync(cancellationToken))
        {
            ventaTotalDiaActual = reader.GetDecimal(reader.GetOrdinal("ventaTotalDiaActual"));
            ventaTotalMesActual = reader.GetDecimal(reader.GetOrdinal("ventaTotalMesActual"));
            totalTransacciones = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones")));
        }

        var ventasPorRestaurante = new List<DashboardTiempoRealRestauranteResponse>();
        if (await reader.NextResultAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                ventasPorRestaurante.Add(new DashboardTiempoRealRestauranteResponse(
                    reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                    reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                    reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                    Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalTransacciones"))),
                    reader.GetDecimal(reader.GetOrdinal("ventaTotal"))));
            }
        }

        return new DashboardTiempoRealResponse(
            businessDayActual,
            inicioMesActual,
            ventaTotalDiaActual,
            ventaTotalMesActual,
            totalTransacciones,
            ventasPorRestaurante);
    }

    private async Task<SqlParameter> ReferenciasAsync(bool incluirProductos, CancellationToken cancellationToken)
    {
        var referencias = await administracion.GetAsync<JsonObject>(
            "api/internal/finanzas/dashboard?incluirProductos=false", cancellationToken);
        if (referencias?["restaurantes"] is not JsonArray || referencias["estadosFactura"] is not JsonArray)
            throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del Dashboard.");

        referencias["productos"] = incluirProductos
            ? System.Text.Json.JsonSerializer.SerializeToNode((await productos.ConsultarAsync(new(Activo: true), cancellationToken))
                .Select(p => new { idProducto = p.IdProducto, codigo = p.Codigo, nombre = p.Nombre, estado = p.Estado }))
            : new JsonArray();
        return new SqlParameter("@ReferenciasVentasJson", SqlDbType.NVarChar, -1) { Value = referencias.ToJsonString() };
    }

    private static SqlParameter[] ParametrosRango(DateTime desde, DateTime hasta, IReadOnlyCollection<int> idsRestaurante) =>
        [
            new("@fechaInicio", SqlDbType.Date) { Value = desde.Date },
            new("@fechaFin", SqlDbType.Date) { Value = hasta.Date },
            new("@idsRestaurante", SqlDbType.NVarChar, -1) { Value = string.Join(',', idsRestaurante) },
        ];
}
