using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    public async Task<bool> PrepararSiguienteCorteAsync(CancellationToken ct)
    {
        var proceso = Guid.NewGuid().ToString("N");
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        var trabajo = await EjecutarPreparacionAsync(conexion, null, "TOMAR", null, proceso, null, null, ct);
        if (trabajo is null) return false;
        var id = Convert.ToInt32(trabajo["id"], CultureInfo.InvariantCulture);
        var intento = Convert.ToInt32(trabajo["intento"], CultureInfo.InvariantCulture);
        var usuario = Convert.ToInt32(trabajo["idUsuario"], CultureInfo.InvariantCulture);
        var actor = new ContextoOperacion(usuario, null, null);
        try
        {
            var alcance = await ObtenerAlcanceTrabajoAsync(usuario, Convert.ToInt32(trabajo["idPais"], CultureInfo.InvariantCulture),
                (string)trabajo["alcanceTiendasJson"]!, false, ct);
            await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var fila = await EjecutarPreparacionAsync(conexion, tx, "PREPARAR", id, proceso,
                JsonSerializer.Serialize(alcance.Permitidos), null, ct)
                ?? throw new InvalidOperationException("No se obtuvo resultado de preparación.");
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_LOTE",
                Id(id), "PREPARAR_PAGOS", "Snapshot de pagos internos preparado. Cruce financiero pendiente.",
                new { IdConciliacion = id, Pagos = fila["pagos"], TieneVentas = fila["tieneVentas"], Intento = intento,
                    VersionPreparacion = "preparacion-1" }, ct);
            await tx.CommitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Preparación fallida del corte {Corte}, intento {Intento}: {Tipo}, SQL {Numero}.",
                id, intento, ex.GetType().Name, (ex.GetBaseException() as SqlException)?.Number);
            var mensaje = ex is UnauthorizedAccessException
                ? "El usuario ya no tiene permiso o acceso al alcance completo. No se prepararon pagos."
                : "No se pudo preparar el corte. Se reintentará hasta tres veces; no se publicaron resultados.";
            await using var tx = await conexion.BeginTransactionAsync(ct);
            var fila = await EjecutarPreparacionAsync(conexion, tx, "FALLAR", id, proceso, null, mensaje, ct);
            if (fila is not null && Convert.ToInt32(fila["actualizado"], CultureInfo.InvariantCulture) == 1)
                await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_LOTE",
                    Id(id), "ERROR_PREPARACION", mensaje, new { IdConciliacion = id, Intento = intento }, ct);
            await tx.CommitAsync(ct);
        }
        return true;
    }

    private async Task<Dictionary<string, object?>?> EjecutarPreparacionAsync(DbConnection conexion, DbTransaction? tx,
        string accion, int? id, string proceso, string? permitidos, string? mensaje, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarAsync(conexion, tx, "finanzas.ConciliacionVentasPreparacion",
            [P("@Accion", accion), P("@IdConciliacion", id), P("@Proceso", proceso),
                P("@Permitidos", permitidos), P("@Mensaje", mensaje)], ct, tiempoMaximo: 60);
        return filas.SingleOrDefault();
    }
}
