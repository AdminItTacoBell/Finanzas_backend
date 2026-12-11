using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql
{
    public async Task<ExportacionLoteCaja?> PrepararBorradorCajaAsync(DateTime fecha, int usuario, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT l.idLiquidacion,l.idUbicacion
            FROM finanzas.Liquidacion l JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            WHERE l.idUsuarioSolicitante=@Usuario AND l.fechaLiquidacion=@Fecha AND t.codigo='CAJA_CHICA_RESTAURANTE'
            ORDER BY l.idLiquidacion;

            SELECT d.idLiquidacion,d.concepto,d.monto,d.montoAprobado,e.codigo AS estadoDetalle,d.motivoRechazo,
                f.nitEmisor,f.nombreEmisor,f.numeroFactura,f.serie,f.fechaEmision,d.idDocumentoNoFiscal,
                CAST(NULL AS varchar(60)) AS numeroDocumento,CAST(NULL AS varchar(100)) AS tipoNombreDocumento,
                c.numeroCuenta AS numeroCuentaContable,c.descripcionCuenta
            FROM finanzas.Liquidacion l JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            JOIN finanzas.LiquidacionDetalle d ON d.idLiquidacion=l.idLiquidacion
            LEFT JOIN finanzas.FacturaSat f ON f.idFacturaSat=d.idFacturaSat
            LEFT JOIN finanzas.CuentaContable c ON c.idCuentaContable=d.idCuentaContable
            LEFT JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado=d.idEstadoDetalle
            WHERE l.idUsuarioSolicitante=@Usuario AND l.fechaLiquidacion=@Fecha AND t.codigo='CAJA_CHICA_RESTAURANTE'
            ORDER BY d.idLiquidacion,d.fechaGasto,d.idLiquidacionDetalle;
            """, new { Fecha = fecha.Date, Usuario = usuario }, cancellationToken: ct));
        var liquidaciones = (await datos.ReadAsync<LiquidacionBorradorCaja>()).AsList();
        if (liquidaciones.Count == 0)
            return null;
        var facturas = (await datos.ReadAsync<FacturaExportacionCaja>()).AsList();
        var idUbicacion = liquidaciones.Select(l => l.IdUbicacion).OfType<int>().FirstOrDefault();
        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        var persona = referencias["Usuario"]?.AsArray().FirstOrDefault(x => x?["idUsuario"]?.GetValue<int>() == usuario);
        var ubicacion = referencias["Ubicacion"]?.AsArray().FirstOrDefault(x => x?["idUbicacion"]?.GetValue<int>() == idUbicacion);
        var codigo = ubicacion?["codigoUbicacion"]?.ToString() ?? "";
        var nombre = persona?["nombre"]?.GetValue<string>() ?? "";
        var fondo = await conexion.ExecuteScalarAsync<decimal>(new CommandDefinition("""
            SELECT TOP(1) montoCheque FROM finanzas.Cheque WHERE idUbicacion=@Ubicacion ORDER BY fechaAsignacion DESC,idCheque DESC;
            """, new { Ubicacion = idUbicacion }, cancellationToken: ct));
        var filas = liquidaciones.Select(l => new LiquidacionExportacionCaja(l.IdLiquidacion, 0, nombre, null, idUbicacion,
            codigo, ubicacion?["nombre"]?.GetValue<string>() ?? "", null, null, null)).ToArray();
        return new("", fecha, 0, fecha, fecha, filas, facturas, new Dictionary<int, decimal> { [idUbicacion] = fondo });
    }

    public async Task<ExportacionLoteCaja?> PrepararExportacionCajaAsync(int idLote, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT numeroLote,fechaGeneracion FROM finanzas.LiquidacionSalidaLote
            WHERE idLiquidacionSalidaLote=@IdLote AND tipoSalida='CAJA_CHICA_RESTAURANTE';

            SELECT DISTINCT l.idUbicacion FROM finanzas.LiquidacionSalidaLoteDetalle d
            JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
            WHERE d.idLiquidacionSalidaLote=@IdLote AND l.idUbicacion IS NOT NULL;
            """, new { IdLote = idLote }, cancellationToken: ct));
        var lote = await datos.ReadSingleOrDefaultAsync<EncabezadoCaja>();
        if (lote is null)
            return null;
        var ids = (await datos.ReadAsync<int>()).ToArray();
        var exportacion = await erp.PostAsync<ReferenciasCaja>("api/internal/finanzas/exportacion-lote-caja",
            new { Fecha = lote.FechaGeneracion.Date, IdsUbicaciones = ids }, ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió las referencias de exportación de Caja Chica.");
        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        referencias["Ubicacion"] = exportacion.Ubicaciones?.DeepClone();
        using var resultado = await EjecutarAsync(conexion, "finanzas.sp_CajaChicaRestaurante_CargarDatosExportacion",
            new DynamicParameters(new { IdLiquidacionSalidaLote = idLote }), ct, referencias);
        var liquidaciones = (await resultado.ReadAsync<LiquidacionExportacionCaja>()).AsList();
        var facturas = (await resultado.ReadAsync<FacturaExportacionCaja>()).AsList();
        var cheques = await conexion.QueryAsync<ChequeParaBorradorCaja>(new CommandDefinition("""
            SELECT CONVERT(int,u.value) AS idUbicacion,c.montoCheque
            FROM OPENJSON(@Ids) u
            CROSS APPLY (
                SELECT TOP(1) montoCheque FROM finanzas.Cheque WHERE idUbicacion=CONVERT(int,u.value)
                ORDER BY fechaAsignacion DESC,idCheque DESC
            ) c;
            """, new { Ids = JsonSerializer.Serialize(ids) }, cancellationToken: ct));
        return new(lote.NumeroLote, lote.FechaGeneracion, exportacion.Semana?.NumeroSemana ?? 0,
            exportacion.Semana?.FechaInicio ?? lote.FechaGeneracion, exportacion.Semana?.FechaFin ?? lote.FechaGeneracion,
            liquidaciones, facturas, cheques.ToDictionary(x => x.IdUbicacion, x => x.MontoCheque));
    }

    private sealed record EncabezadoCaja(string NumeroLote, DateTime FechaGeneracion);
    private sealed record ReferenciasCaja(SemanaCaja? Semana, JsonArray? Ubicaciones);
    private sealed record SemanaCaja(int NumeroSemana, DateTime FechaInicio, DateTime FechaFin);
    private sealed record ChequeParaBorradorCaja(int IdUbicacion, decimal MontoCheque);
    private sealed record LiquidacionBorradorCaja(int IdLiquidacion, int? IdUbicacion);
}
