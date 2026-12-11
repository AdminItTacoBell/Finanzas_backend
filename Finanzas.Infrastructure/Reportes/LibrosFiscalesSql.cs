using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json.Nodes;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Auditoria;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed class LibrosFiscalesSql(
    IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion) : ILibrosFiscales
{
    public async Task<ReporteLibroVentasLoteResponse> GenerarVentasAsync(int mes, int anio, int? folioInicial,
        int[] tiendas, ContextoOperacion solicitud, CancellationToken ct)
    {
        if (tiendas.Length == 0)
            return new(mes, anio, 0, []);

        var referencias = await ObtenerReferenciasAsync(tiendas, incluirVentas: true, ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var libros = new List<ReporteLibroVentasResponse>();
        foreach (var tienda in tiendas.Distinct().Order())
        {
            var libro = await GenerarLibroAsync(conexion, transaccion, tienda, mes, anio,
                tiendas.Length == 1 ? folioInicial : null, solicitud.UsuarioId, referencias, ct);
            if (libro is null)
                continue;

            await AuditoriaFinancieraSql.RegistrarAsync(conexion, transaccion, solicitud, "LIBROS_FISCALES", "LIBRO_VENTAS",
                libro.IdLibroVentaPeriodo.ToString(CultureInfo.InvariantCulture), "GENERAR_LIBRO_VENTAS",
                $"Libro de Ventas generado para la tienda {libro.CodigoRestaurante}.",
                new
                {
                    libro.IdRestaurante, libro.CodigoRestaurante, libro.Mes, libro.Anio,
                    libro.FolioInicial, libro.FolioFinal, libro.TotalFacturasMes
                }, ct);
            libros.Add(libro);
        }

        await transaccion.CommitAsync(ct);
        return new(mes, anio, libros.Count, libros);
    }

    public async Task RegistrarComprasAsync(LibroComprasGenerado libro, ContextoOperacion solicitud, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, null, solicitud, "LIBROS_FISCALES", "LIBRO_COMPRAS",
            $"{libro.Anio:D4}-{libro.Mes:D2}-{libro.FolioInicial}", "GENERAR_LIBRO_COMPRAS",
            "Libro de Compras generado y descargado.", libro, ct);
    }

    private static async Task<ReporteLibroVentasResponse?> GenerarLibroAsync(DbConnection conexion, DbTransaction transaccion,
        int idRestaurante, int mes, int anio, int? folioInicial, int? creadoPor, string referencias, CancellationToken ct)
    {
        await using var command = conexion.CreateCommand();
        command.Transaction = transaccion;
        command.CommandText = "finanzas.GetReporteLibroVentas";
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 180;
        command.Parameters.Add(new SqlParameter("@idRestaurante", SqlDbType.Int) { Value = idRestaurante });
        command.Parameters.Add(new SqlParameter("@mes", SqlDbType.TinyInt) { Value = mes });
        command.Parameters.Add(new SqlParameter("@anio", SqlDbType.SmallInt) { Value = anio });
        command.Parameters.Add(new SqlParameter("@folioInicial", SqlDbType.Int) { Value = (object?)folioInicial ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@creadoPor", SqlDbType.Int) { Value = (object?)creadoPor ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@ReferenciasLibrosJson", SqlDbType.NVarChar, -1) { Value = referencias });

        await using var reader = await command.ExecuteReaderAsync(ct);

        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var idLibroVentaPeriodo = reader.GetInt64(reader.GetOrdinal("idLibroVentaPeriodo"));
        var header = new
        {
            IdRestaurante = reader.GetInt32(reader.GetOrdinal("idRestaurante")),
            CodigoRestaurante = reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
            NombreRestaurante = reader.GetString(reader.GetOrdinal("nombre")),
            NombreGenerado = LeerTextoOpcional(reader, "nombreGenerado"),
            RazonSocial = LeerTextoOpcional(reader, "razonSocial"),
            Direccion1 = LeerTextoOpcional(reader, "direccion1"),
            DireccionFiscal = LeerTextoOpcional(reader, "direccionFiscal"),
            Nit = LeerTextoOpcional(reader, "nit"),
            FolioInicial = reader.GetInt32(reader.GetOrdinal("folio_inicial")),
            FolioFinal = reader.GetInt32(reader.GetOrdinal("folio_final")),
            Mes = reader.GetByte(reader.GetOrdinal("mes")),
            Anio = reader.GetInt16(reader.GetOrdinal("anio")),
            FechaInicio = reader.GetDateTime(reader.GetOrdinal("fechaInicio")),
            FechaFin = reader.GetDateTime(reader.GetOrdinal("fechaFin")),
            UltimaGeneracion = reader.GetDateTime(reader.GetOrdinal("ultimaGeneracion")),
            TotalFacturasMes = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("totalFacturasMes"))),
        };

        var detalles = new List<ReporteLibroVentasDetalleResponse>();
        var resumenVentas = new List<ReporteLibroVentasResumenSerieResponse>();
        var facturasAnuladas = new List<ReporteLibroVentasAnuladaSerieResponse>();

        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            detalles.Add(new ReporteLibroVentasDetalleResponse(
                reader.GetDateTime(reader.GetOrdinal("fecha_operacion")),
                reader.GetInt32(reader.GetOrdinal("dia")),
                reader.GetString(reader.GetOrdinal("tipo_documento")),
                reader.GetString(reader.GetOrdinal("serie_documento")),
                reader.GetInt32(reader.GetOrdinal("correlativo_desde")),
                reader.GetInt32(reader.GetOrdinal("correlativo_hasta")),
                reader.GetInt32(reader.GetOrdinal("totalDocumentos")),
                reader.GetDecimal(reader.GetOrdinal("montoTotal"))));
        }

        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            resumenVentas.Add(new ReporteLibroVentasResumenSerieResponse(
                reader.GetString(reader.GetOrdinal("serie_documento")),
                reader.GetInt32(reader.GetOrdinal("inicial")),
                reader.GetInt32(reader.GetOrdinal("final")),
                reader.GetInt32(reader.GetOrdinal("totalDocumentos")),
                reader.GetDecimal(reader.GetOrdinal("ventaBienes")),
                reader.GetDecimal(reader.GetOrdinal("iva")),
                reader.GetDecimal(reader.GetOrdinal("total"))));
        }

        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            facturasAnuladas.Add(new ReporteLibroVentasAnuladaSerieResponse(
                reader.GetString(reader.GetOrdinal("serie_documento")),
                reader.GetInt32(reader.GetOrdinal("totalDocumentos")),
                reader.GetDecimal(reader.GetOrdinal("ventaBienes")),
                reader.GetDecimal(reader.GetOrdinal("iva")),
                reader.GetDecimal(reader.GetOrdinal("total"))));
        }

        return new ReporteLibroVentasResponse(
            idLibroVentaPeriodo,
            header.IdRestaurante,
            header.CodigoRestaurante,
            header.NombreRestaurante,
            header.NombreGenerado,
            header.RazonSocial,
            header.Direccion1,
            header.DireccionFiscal,
            header.Nit,
            header.FolioInicial,
            header.FolioFinal,
            header.Mes,
            header.Anio,
            header.FechaInicio,
            header.FechaFin,
            header.UltimaGeneracion,
            header.TotalFacturasMes,
            detalles,
            resumenVentas,
            facturasAnuladas);
    }

    private static string? LeerTextoOpcional(DbDataReader reader, string columna)
    {
        var ordinal = reader.GetOrdinal(columna);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    public async Task<ResumenLibroVentasResponse> ObtenerResumenAsync(int mes, int anio, int[] tiendas, CancellationToken ct)
    {
        var filas = await ConsultarAsync("finanzas.GetResumenLibroVentas", mes, anio, tiendas, true, reader =>
            new ResumenLibroVentasTienda(reader.GetInt32(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : new(reader.GetInt64(2), reader.GetDecimal(3), reader.GetDecimal(4), reader.GetDecimal(5)),
                reader.IsDBNull(6) ? null : new(reader.GetInt64(6), reader.GetDecimal(7), reader.GetDecimal(8), reader.GetDecimal(9))), ct);
        return new(mes, anio, filas, ImporteLibroVentas.Sumar(filas.Select(fila => fila.Ventas).OfType<ImporteLibroVentas>()),
            ImporteLibroVentas.Sumar(filas.Select(fila => fila.NotasCredito).OfType<ImporteLibroVentas>()));
    }

    public async Task<ReporteLibroVentasHistorialResponse> ObtenerHistorialAsync(int? mes, int? anio, int[] tiendas, CancellationToken ct)
    {
        var filas = await ConsultarAsync("finanzas.GetLibroVentasPeriodos", mes, anio, tiendas, false, reader =>
            new ReporteLibroVentasHistorialFilaResponse(
                reader.GetInt64(reader.GetOrdinal("idLibroVentaPeriodo")),
                reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                reader.GetByte(reader.GetOrdinal("mes")),
                reader.GetInt16(reader.GetOrdinal("anio")),
                reader.GetInt32(reader.GetOrdinal("folio_inicial")),
                reader.GetInt32(reader.GetOrdinal("folio_final")),
                reader.GetInt32(reader.GetOrdinal("estado_libro")),
                reader.GetDateTime(reader.GetOrdinal("ultimaGeneracion")),
                reader.GetInt32(reader.GetOrdinal("totalFacturasMes")),
                reader.GetInt32(reader.GetOrdinal("totalSeriesVenta")),
                reader.GetInt32(reader.GetOrdinal("totalNotasCredito"))), ct);
        return new(mes, anio, filas.Select(fila => fila.IdRestaurante).Distinct().Count(),
            filas.Sum(fila => fila.TotalFacturasMes), filas.Sum(fila => fila.TotalSeriesVenta),
            filas.Sum(fila => fila.TotalNotasCredito), filas);
    }

    private async Task<List<T>> ConsultarAsync<T>(string procedimiento, int? mes, int? anio, int[] tiendas,
        bool incluirVentas, Func<DbDataReader, T> mapear, CancellationToken ct)
    {
        if (tiendas.Length == 0)
            return [];

        var referencias = await ObtenerReferenciasAsync(tiendas, incluirVentas, ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var comando = conexion.CreateCommand();
        comando.CommandText = procedimiento;
        comando.CommandType = CommandType.StoredProcedure;
        comando.CommandTimeout = 180;
        comando.Parameters.Add(new SqlParameter("@mes", SqlDbType.TinyInt) { Value = (object?)mes ?? DBNull.Value });
        comando.Parameters.Add(new SqlParameter("@anio", SqlDbType.SmallInt) { Value = (object?)anio ?? DBNull.Value });
        comando.Parameters.Add(new SqlParameter("@idsRestaurante", SqlDbType.NVarChar, -1) { Value = string.Join(",", tiendas) });
        comando.Parameters.Add(new SqlParameter("@ReferenciasLibrosJson", SqlDbType.NVarChar, -1) { Value = referencias });

        try
        {
            await using var reader = await comando.ExecuteReaderAsync(ct);
            var filas = new List<T>();
            while (await reader.ReadAsync(ct))
                filas.Add(mapear(reader));
            return filas;
        }
        catch (SqlException ex) when (ex.Number is 2812 or -2 or 50014)
        {
            var mensaje = ex.Number switch
            {
                50014 => "Revisa los estados activos de factura emitida y anulada para consultar el Libro de Ventas.",
                -2 => "El Libro de Ventas tardó demasiado. Reduce la cantidad de restaurantes e intenta de nuevo.",
                _ => "El Libro de Ventas no está disponible. Contacta a soporte si el problema continúa."
            };
            throw new ExternalServiceUnavailableException(mensaje, ex);
        }
    }

    private async Task<string> ObtenerReferenciasAsync(int[] tiendas, bool incluirVentas, CancellationToken ct)
    {
        var referencias = await administracion.PostAsync<JsonObject>("api/internal/finanzas/libros-ventas",
            new { IdsRestaurante = tiendas, IncluirVentas = incluirVentas }, ct);
        if (referencias?["restaurantes"] is not JsonArray ||
            (incluirVentas && (referencias["puntosVenta"] is not JsonArray || referencias["estadosFactura"] is not JsonArray)))
            throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del Libro de Ventas.");
        return referencias.ToJsonString();
    }
}
