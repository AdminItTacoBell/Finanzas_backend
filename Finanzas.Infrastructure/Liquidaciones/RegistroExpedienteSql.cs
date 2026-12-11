using System.Data.Common;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Liquidaciones;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal static class RegistroExpedienteSql
{
    internal static readonly JsonSerializerOptions JsonAuditoria = new(JsonSerializerDefaults.Web);

    internal static async Task<Dictionary<int, FacturaDisponible>> LeerFacturasAsync(DbConnection conexion, DbTransaction tx, int[] ids,
        CancellationToken ct, int? idLiquidacionActual = null)
    {
        try
        {
            foreach (var id in ids)
            {
                await conexion.ExecuteAsync(new CommandDefinition("""
                    DECLARE @Resultado int;
                    EXEC @Resultado=sys.sp_getapplock @Resource=@Recurso,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000;
                    IF @Resultado<0 THROW 51000,'No se pudo reservar la factura SAT. Vuelve a intentar.',1;
                    """, new { Recurso = FormattableString.Invariant($"Liquidaciones:FacturaSat:{id}") }, tx, cancellationToken: ct));
            }
        }
        catch (SqlException ex) when (ex.Number == 51000)
        {
            throw new FacturaSatNoDisponibleException(ex.Message);
        }
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT idFacturaSat,fechaEmision,montoTotal FROM finanzas.FacturaSat WHERE idFacturaSat IN @Ids AND estadoInterno=1;
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM finanzas.LiquidacionDetalle
                WHERE idFacturaSat IN @Ids AND (@IdLiquidacion IS NULL OR idLiquidacion<>@IdLiquidacion)) THEN 1 ELSE 0 END AS bit);
            """, new { Ids = ids, IdLiquidacion = idLiquidacionActual }, tx, cancellationToken: ct));
        var facturas = (await resultado.ReadAsync<FacturaDisponible>()).ToDictionary(x => x.IdFacturaSat);
        if (facturas.Count != ids.Length)
            throw new FacturaSatNoDisponibleException("Una o más facturas seleccionadas no existen o no están disponibles.");
        if (await resultado.ReadSingleAsync<bool>())
            throw new FacturaSatNoDisponibleException("Una o más facturas seleccionadas ya fueron utilizadas en otra liquidación.");
        return facturas;
    }

    internal static Task AuditarExpedienteAsync(DbConnection conexion, DbTransaction tx, DatosRevision revision, string accion, string estado,
        string descripcion, object? solicitud, CancellationToken ct) =>
        conexion.ExecuteAsync(new CommandDefinition("""
            INSERT finanzas.LiquidacionAuditoria (idLiquidacion,tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT l.idLiquidacion,'Liquidacion',CONVERT(varchar(20),l.idLiquidacion),@Accion,
                (SELECT l.idLiquidacion,l.idTipoLiquidacion,l.idCheque,l.idUbicacion,l.idUsuarioSolicitante,l.idUsuarioAprobador,
                    l.numeroLiquidacion,l.numeroParcial,l.fechaLiquidacion,l.montoTotal,l.montoAprobado,l.idEstadoActual,
                    l.observaciones,l.fechaEnvio,l.fechaAprobacion,l.fechaCierre,l.creadoPor,l.fechaCreado,l.modificadoPor,l.fechaModificado,
                    @Estado AS estadoActual FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                @Descripcion,@Usuario,@Fecha,@IpOrigen,@Solicitud
            FROM finanzas.Liquidacion l WHERE l.idLiquidacion=@Id;
            """, new { revision.Id, revision.Usuario, revision.Fecha, revision.IpOrigen, Accion = accion, Estado = estado,
                Descripcion = descripcion[..Math.Min(descripcion.Length, 255)], Solicitud = solicitud is null ? null : JsonSerializer.Serialize(solicitud, JsonAuditoria) },
            tx, cancellationToken: ct));

    internal sealed record FacturaDisponible(int IdFacturaSat, DateTime FechaEmision, decimal MontoTotal);
    internal sealed record DatosRevision(int Id, int Usuario, DateTime Fecha, string? IpOrigen);
}
