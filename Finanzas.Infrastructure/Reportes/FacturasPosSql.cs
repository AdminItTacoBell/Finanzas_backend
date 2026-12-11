using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed class FacturasPosSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion) : IFacturasPos
{
    private const string AlcanceSql = """
        EXISTS (SELECT 1 FROM STRING_SPLIT(@alcance, ',') ids
                WHERE TRY_CONVERT(int, ids.value) = f.idRestaurante)
        """;

    public async Task<PaginaFacturasPos> ObtenerPaginaAsync(ConsultaFacturasPos consulta, CancellationToken ct)
    {
        if (consulta.IdsRestaurante.Length == 0)
            return new([], consulta.Page, consulta.PageSize, 0, 1);

        var referencias = await ObtenerReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "finanzas.GetFacturasCatalogoApi";
        comando.CommandType = CommandType.StoredProcedure;
        comando.CommandTimeout = 120;
        comando.Parameters.Add(new SqlParameter("@page", consulta.Page));
        comando.Parameters.Add(new SqlParameter("@pageSize", consulta.PageSize));
        comando.Parameters.Add(new SqlParameter("@fechaDesde", SqlDbType.Date) { Value = FechaSql(consulta.FechaDesde) });
        comando.Parameters.Add(new SqlParameter("@fechaHasta", SqlDbType.Date) { Value = FechaSql(consulta.FechaHasta) });
        comando.Parameters.Add(new SqlParameter("@idsRestaurante", SqlDbType.NVarChar, -1) { Value = string.Join(',', consulta.IdsRestaurante) });
        comando.Parameters.Add(new SqlParameter("@idsPuntoVenta", SqlDbType.NVarChar, -1) { Value = ListaSql(consulta.IdsPuntoVenta) });
        comando.Parameters.Add(new SqlParameter("@idsTipoPago", SqlDbType.NVarChar, -1) { Value = ListaSql(consulta.IdsTipoPago) });
        comando.Parameters.Add(new SqlParameter("@searchTerm", SqlDbType.NVarChar, 100) { Value = (object?)consulta.SearchTerm ?? DBNull.Value });
        comando.Parameters.Add(new SqlParameter("@numeroFactura", SqlDbType.BigInt) { Value = (object?)consulta.NumeroFactura ?? DBNull.Value });
        comando.Parameters.Add(new SqlParameter("@montoBusqueda", SqlDbType.Decimal)
            { Precision = 18, Scale = 2, Value = (object?)consulta.MontoBusqueda ?? DBNull.Value });
        comando.Parameters.Add(new SqlParameter("@restaurantesJson", SqlDbType.NVarChar, -1)
            { Value = referencias.Restaurantes });

        var facturas = new List<FacturaResponse>();
        var total = 0;
        try
        {
            await using var reader = await comando.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                facturas.Add(MapFactura(reader));

            if (await reader.NextResultAsync(ct) && await reader.ReadAsync(ct))
                total = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalCount")));
        }
        catch (SqlException ex) when (ex.Number == 2812)
        {
            throw new ExternalServiceUnavailableException(
                "El listado de facturas no está disponible. Contacta a soporte si el problema continúa.", ex);
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            throw new ExternalServiceUnavailableException(
                "La consulta de facturas tardó demasiado. Reduce el rango de fechas e intenta de nuevo.", ex);
        }

        var enriquecidas = await ConTiposPagoAsync(conexion, facturas, referencias.TiposPago, ct);
        return new(enriquecidas, consulta.Page, consulta.PageSize, total,
            total == 0 ? 1 : (int)Math.Ceiling(total / (double)consulta.PageSize));
    }

    public async Task<FacturaResponse?> ObtenerEncabezadoAsync(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (consulta.IdsRestaurante.Length == 0)
            return null;

        var referencias = await ObtenerReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        var sql = $"""
            SELECT f.*, COALESCE(r.codigoRestaurante, 0) AS codigoRestaurante
            FROM finanzas.Factura f
            LEFT JOIN OPENJSON(@restaurantes) WITH (idRestaurante int, codigoRestaurante int) r
                ON r.idRestaurante = f.idRestaurante
            WHERE f.idFactura = @idFactura AND {AlcanceSql};
            """;
        FacturaResponse? factura;
        await using (var lector = await conexion.ExecuteReaderAsync(new CommandDefinition(sql,
            new { consulta.IdFactura, Alcance = string.Join(',', consulta.IdsRestaurante), referencias.Restaurantes },
            cancellationToken: ct)))
        {
            factura = await lector.ReadAsync(ct) ? MapFactura(lector) : null;
        }

        if (factura is null)
            return null;

        var enriquecidas = await ConTiposPagoAsync(conexion, [factura], referencias.TiposPago, ct);
        return enriquecidas.Single();
    }

    public async Task<IReadOnlyList<FacturaDetalleResponse>> ObtenerDetalleAsync(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (consulta.IdsRestaurante.Length == 0)
            return [];

        await using var conexion = conexiones.CreateConnection();
        var sql = $"""
            SELECT fd.idFacturaDetalle, fd.idFactura, fd.idProducto, CAST(NULL AS int) AS codigoProducto,
                CAST(NULL AS varchar(150)) AS nombreProducto, fd.cantidad, fd.precio, fd.subtotal,
                fd.codigoDescuento, fd.montoDescuento, fd.estadoLinea, fd.estado
            FROM finanzas.FacturaDetalle fd
            JOIN finanzas.Factura f ON f.idFactura = fd.idFactura
            WHERE f.idFactura = @idFactura AND {AlcanceSql}
            ORDER BY fd.idFacturaDetalle;
            """;
        var filas = (await conexion.QueryAsync<FacturaDetalleResponse>(new CommandDefinition(sql,
            new { consulta.IdFactura, Alcance = string.Join(',', consulta.IdsRestaurante) }, cancellationToken: ct))).AsList();
        if (filas.Count == 0)
            return filas;

        var productos = await administracion.PostAsync<ProductoReferencia[]>("api/internal/finanzas/productos",
            filas.Select(fila => fila.IdProducto).Distinct().ToArray(), ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió el catálogo de productos.");

        var catalogo = productos.ToDictionary(producto => producto.IdProducto);
        return filas.Select(fila => catalogo.TryGetValue(fila.IdProducto, out var producto)
            ? fila with { CodigoProducto = producto.Codigo, NombreProducto = producto.Nombre } : fila).ToArray();
    }

    public async Task<IReadOnlyList<FacturaPagoResponse>> ObtenerPagosAsync(ConsultaFacturaPos consulta, CancellationToken ct)
    {
        if (consulta.IdsRestaurante.Length == 0)
            return [];

        var referencias = await ObtenerReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        var sql = $"""
            SELECT fp.idFacturaPago, fp.idFactura, fp.idTipoPago,
                COALESCE(tp.nombre COLLATE SQL_Latin1_General_CP1_CI_AS, CONCAT('Tipo ', fp.idTipoPago)) AS tipoPago,
                fp.monto, fp.autorizacion, fp.referencia, fp.noCourierOrder, fp.tarjeta, fp.afiliacion, fp.estado
            FROM finanzas.FacturaPago fp
            JOIN finanzas.Factura f ON f.idFactura = fp.idFactura
            LEFT JOIN OPENJSON(@tiposPago) WITH (idTipoPago int, nombre varchar(150)) tp ON tp.idTipoPago = fp.idTipoPago
            WHERE f.idFactura = @idFactura AND {AlcanceSql}
            ORDER BY fp.idFacturaPago;
            """;
        return (await conexion.QueryAsync<FacturaPagoResponse>(new CommandDefinition(sql,
            new { consulta.IdFactura, Alcance = string.Join(',', consulta.IdsRestaurante), referencias.TiposPago },
            cancellationToken: ct))).AsList();
    }

    private async Task<(string Restaurantes, string TiposPago)> ObtenerReferenciasAsync(CancellationToken ct)
    {
        var referencias = await administracion.GetAsync<JsonObject>("api/internal/finanzas/ventas-efectivo", ct);
        if (referencias?["restaurantes"] is not JsonArray restaurantes || referencias["tiposPago"] is not JsonArray tiposPago)
            throw new ExternalServiceUnavailableException("Administración no devolvió el catálogo de facturas.");

        return (restaurantes.ToJsonString(), tiposPago.ToJsonString());
    }

    private static async Task<IReadOnlyList<FacturaResponse>> ConTiposPagoAsync(DbConnection conexion,
        IReadOnlyCollection<FacturaResponse> facturas, string tiposPago, CancellationToken ct)
    {
        if (facturas.Count == 0)
            return [];

        const string sql = """
            SELECT DISTINCT fp.idFactura,
                COALESCE(tp.nombre COLLATE SQL_Latin1_General_CP1_CI_AS, CONCAT('Tipo ', fp.idTipoPago)) AS tipoPago
            FROM finanzas.FacturaPago fp
            LEFT JOIN OPENJSON(@tiposPago) WITH (idTipoPago int, nombre varchar(150)) tp ON tp.idTipoPago = fp.idTipoPago
            WHERE fp.idFactura IN @idsFactura
            ORDER BY fp.idFactura, tipoPago;
            """;
        var filas = await conexion.QueryAsync<TipoPagoFactura>(new CommandDefinition(sql,
            new { idsFactura = facturas.Select(factura => factura.IdFactura).ToArray(), tiposPago }, cancellationToken: ct));
        var tipos = filas.GroupBy(fila => fila.IdFactura).ToDictionary(grupo => grupo.Key,
            grupo => string.Join(", ", grupo.Select(fila => fila.TipoPago)));
        return facturas.Select(factura => factura with
            { TipoPago = tipos.GetValueOrDefault(factura.IdFactura, string.Empty) }).ToArray();
    }

    private static object FechaSql(DateOnly? fecha) => fecha.HasValue ? fecha.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value;
    private static object ListaSql(int[] ids) => ids.Length > 0 ? string.Join(',', ids) : DBNull.Value;
    private sealed record TipoPagoFactura(long IdFactura, string TipoPago);
    private sealed record ProductoReferencia(int IdProducto, int Codigo, string Nombre);

    private static FacturaResponse MapFactura(DbDataReader reader) => new(
        reader.GetInt64(reader.GetOrdinal("idFactura")),
        reader.GetInt64(reader.GetOrdinal("noFactura")),
        reader.GetString(reader.GetOrdinal("serie")),
        reader.GetDateTime(reader.GetOrdinal("fecha")),
        reader.IsDBNull(reader.GetOrdinal("hora")) ? null : reader.GetFieldValue<TimeSpan>(reader.GetOrdinal("hora")),
        reader.IsDBNull(reader.GetOrdinal("bussinesDay")) ? null : reader.GetDateTime(reader.GetOrdinal("bussinesDay")),
        reader.IsDBNull(reader.GetOrdinal("codigoCajero")) ? null : reader.GetInt32(reader.GetOrdinal("codigoCajero")),
        reader.IsDBNull(reader.GetOrdinal("nombreCajero")) ? null : reader.GetString(reader.GetOrdinal("nombreCajero")),
        reader.IsDBNull(reader.GetOrdinal("codigoGerente")) ? null : reader.GetInt32(reader.GetOrdinal("codigoGerente")),
        reader.IsDBNull(reader.GetOrdinal("nombreGerente")) ? null : reader.GetString(reader.GetOrdinal("nombreGerente")),
        reader.GetDecimal(reader.GetOrdinal("montoTotal")),
        reader.GetDecimal(reader.GetOrdinal("montoDescuento")),
        reader.GetInt32(reader.GetOrdinal("cantidadLineas")),
        reader.GetInt32(reader.GetOrdinal("idDestino")),
        reader.IsDBNull(reader.GetOrdinal("nit")) ? null : reader.GetString(reader.GetOrdinal("nit")),
        reader.IsDBNull(reader.GetOrdinal("cliente")) ? null : reader.GetString(reader.GetOrdinal("cliente")),
        reader.GetInt32(reader.GetOrdinal("idEstadoFactura")),
        reader.GetInt32(reader.GetOrdinal("idRestaurante")),
        reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
        reader.GetInt32(reader.GetOrdinal("idPuntoVenta")),
        reader.GetInt32(reader.GetOrdinal("estado")),
        string.Empty);
}
