using System.Data;
using System.Data.Common;
using System.Text.Json;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    private sealed class ReportCursor(DbCommand command,DbDataReader reader,DbConnection connection) : IAsyncDisposable
    {
        internal DbDataReader Reader=>reader;
        public async ValueTask DisposeAsync(){await reader.DisposeAsync();await command.DisposeAsync();await connection.DisposeAsync();}
    }
    internal static async IAsyncEnumerable<string> HojasCredomaticConsolidadasAsync(DbDataReader reader,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        // Orden de resultados del SP. El orden visible de las pestañas lo define ExportSheets.
        string[] vistas = ["CONCILIACION","PENDIENTES","SIN_REGISTRO","RESTAURANTES","BASE","DIARIO","LIQUIDACIONES","DESCUENTOS","RESUMEN"];
        for (var i = 0; i < vistas.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 0 && !await reader.NextResultAsync(ct))
                throw new InvalidDataException($"El reporte consolidado no devolvió la hoja {vistas[i]}.");
            yield return vistas[i];
        }
        if (await reader.NextResultAsync(ct))
            throw new InvalidDataException("El reporte consolidado devolvió más hojas de las esperadas.");
    }

    private async IAsyncEnumerable<(string View, DbDataReader Reader)> LeerHojasExcelAsync(int id, string proveedor,
        int? restaurantId, AlcanceConciliacion scope, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        if (scope.Consolidado && proveedor == "CREDOMATIC")
        {
            await using var cursor = await OpenExportCursorAsync(id,"EXCEL_CREDOMATIC",restaurantId,scope,ct);
            await foreach (var vista in HojasCredomaticConsolidadasAsync(cursor.Reader,ct))
                yield return (vista,cursor.Reader);
            yield break;
        }
        foreach (var hoja in ExportSheets(proveedor).OrderBy(d=>d.View=="RESUMEN"?4:d.View=="RESTAURANTES"?3:d.View=="DIARIO"?2:d.View=="DESCUENTOS"?1:0))
        {
            await using var cursor = await OpenExportCursorAsync(id,hoja.View,restaurantId,scope,ct);
            yield return (hoja.View,cursor.Reader);
        }
    }

    private async Task<ReportCursor> OpenExportCursorAsync(int id, string vista, int? idRestaurante, AlcanceConciliacion scope, CancellationToken ct)
    {
        var referencias = await ObtenerReferenciasAsync(ct);
        var conexion = _conexiones.CreateConnection();
        var comando = conexion.CreateCommand();
        try
        {
            await conexion.OpenAsync(ct);
            comando.CommandType = CommandType.StoredProcedure;
            comando.CommandText = "finanzas.ConciliacionVentasReportes";
            comando.CommandTimeout = 90;
            foreach (var parametro in new[]
            {
                P("@IdConciliacion", id), P("@IdPais", scope.IdPais), P("@Permitidos", JsonSerializer.Serialize(scope.Permitidos)),
                P("@Vista", vista), P("@Desde", scope.Desde), P("@Hasta", scope.Hasta), P("@IdRestaurante", idRestaurante), P("@Exportar", true)
            })
                comando.Parameters.Add(parametro);
            if (scope.Consolidado) comando.Parameters.Add(P("@Consolidado", true));
            if (scope.PublicadosHastaUtc.HasValue) comando.Parameters.Add(P("@PublicadosHastaUtc", scope.PublicadosHastaUtc));
            comando.Parameters.Add(new SqlParameter("@ReferenciasConciliacionJson", SqlDbType.NVarChar, -1) { Value = referencias });
            return new(comando, await comando.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct), conexion);
        }
        catch (Exception error)
        {
            await comando.DisposeAsync();
            await conexion.DisposeAsync();
            if (error is SqlException { Number: 52001 })
                throw new KeyNotFoundException("Corte fuera de alcance.", error);
            if (error is SqlException { Number: >= 52000 and <= 52020 })
                throw new InvalidOperationException(error.Message, error);
            if (error is SqlException { Number: -2 or 2812 or 8144 or 8145 })
                throw new ExternalServiceUnavailableException("El reporte tardó demasiado o no está disponible. Intenta con un rango más corto.", error);
            throw;
        }
    }
}
