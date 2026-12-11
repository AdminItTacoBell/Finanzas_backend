namespace Finanzas.Infrastructure.Dashboard;

// Lecturas parametrizadas. Sin SP nuevos, escrituras, NOLOCK ni índices adicionales.
internal static class DashboardOperativoConsultas
{
    private const string CatalogoUbicaciones = """
        OPENJSON(@CatalogoUbicaciones) WITH (idUbicacion int '$.IdUbicacion',
          codigoUbicacion nvarchar(100) '$.CodigoUbicacion', nombre nvarchar(500) '$.Nombre')
        """;

    internal static readonly string Validacion = """
        SELECT t.codigo Tipo, COUNT(*) Cantidad, SUM(d.monto) Monto
        FROM finanzas.LiquidacionDetalle d
        JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
        JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
        WHERE ((t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja)))
            OR (t.codigo='VIATICO_BODEGA' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Bodega))))
          AND t.codigo IN ('CAJA_CHICA_RESTAURANTE','VIATICO_BODEGA')
          AND l.idEstadoActual IN (1003,1004) AND d.idEstadoDetalle=1101
        GROUP BY t.codigo
        """;

    internal const string Fondos = """
        SELECT t.codigo Tipo, COUNT(*) Cantidad, SUM(c.saldoActual) Monto
        FROM finanzas.Cheque c JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=c.idTipoLiquidacion
        WHERE c.idEstado IN (1200,1201) AND t.codigo IN ('CAJA_CHICA_RESTAURANTE','VIATICO_BODEGA')
          AND ((t.codigo='CAJA_CHICA_RESTAURANTE' AND c.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja)))
            OR (t.codigo='VIATICO_BODEGA' AND c.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Bodega))))
        GROUP BY t.codigo
        """;

    internal static readonly string Reposicion = """
        SELECT COUNT(*) Cantidad, COALESCE(SUM(r.montoReintegro),0) Monto
        FROM finanzas.LiquidacionReintegro r
        JOIN finanzas.Liquidacion l ON l.idLiquidacion=r.idLiquidacion
        JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
        WHERE t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idEstadoActual IN (1005,1007,1008,1009,1010)
          AND r.idEstado IN (1300,1301)
          AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja))
          AND NOT EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle ld WHERE ld.idLiquidacionReintegro=r.idLiquidacionReintegro)
        """;

    internal const string Gastos = $"""
        SELECT TOP (10) CONCAT(u.codigoUbicacion,' - ',u.nombre) Ubicacion,
          SUM(COALESCE(d.montoAprobado,d.monto)) Monto
        FROM finanzas.LiquidacionDetalle d
        JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
        JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
        JOIN {CatalogoUbicaciones} u ON u.idUbicacion=l.idUbicacion
        WHERE ((t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja)))
            OR (t.codigo='VIATICO_BODEGA' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Bodega))))
          AND t.codigo IN ('CAJA_CHICA_RESTAURANTE','VIATICO_BODEGA')
          AND d.idEstadoDetalle IN (1103,1105) AND l.idEstadoActual IN (1005,1007,1008,1009,1010,1011)
          AND d.fechaGasto>=@Desde AND d.fechaGasto<@Fin
        GROUP BY u.idUbicacion,u.codigoUbicacion,u.nombre ORDER BY Monto DESC,u.idUbicacion
        """;

    internal const string Pendientes = $"""
        WITH Pendientes AS (
          SELECT l.idLiquidacion Id, t.codigo Tipo, CONCAT(u.codigoUbicacion,' - ',u.nombre) Ubicacion,
            l.numeroLiquidacion Referencia, SUM(d.monto) Monto,
            (SELECT MAX(h.fechaAccion) FROM finanzas.LiquidacionHistorialEstado h
             WHERE h.idLiquidacion=l.idLiquidacion AND h.idEstado=l.idEstadoActual) Desde
          FROM finanzas.Liquidacion l JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
          JOIN finanzas.LiquidacionDetalle d ON d.idLiquidacion=l.idLiquidacion
          JOIN {CatalogoUbicaciones} u ON u.idUbicacion=l.idUbicacion
          WHERE t.codigo IN ('CAJA_CHICA_RESTAURANTE','VIATICO_BODEGA')
            AND ((t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja)))
              OR (t.codigo='VIATICO_BODEGA' AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Bodega))))
            AND l.idEstadoActual IN (1003,1004) AND d.idEstadoDetalle=1101
          GROUP BY l.idLiquidacion,l.numeroLiquidacion,l.idEstadoActual,t.codigo,u.codigoUbicacion,u.nombre
          UNION ALL
          SELECT l.idLiquidacion, 'REPOSICION', CONCAT(u.codigoUbicacion,' - ',u.nombre),l.numeroLiquidacion,
            r.montoReintegro, (SELECT MAX(h.fechaAccion) FROM finanzas.LiquidacionHistorialEstado h
             WHERE h.idLiquidacion=l.idLiquidacion AND h.idEstado=l.idEstadoActual)
          FROM finanzas.LiquidacionReintegro r JOIN finanzas.Liquidacion l ON l.idLiquidacion=r.idLiquidacion
          JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
          JOIN {CatalogoUbicaciones} u ON u.idUbicacion=l.idUbicacion
          WHERE t.codigo='CAJA_CHICA_RESTAURANTE' AND l.idEstadoActual IN (1005,1007,1008,1009,1010)
            AND r.idEstado IN (1300,1301)
            AND l.idUbicacion IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Caja))
            AND NOT EXISTS(SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle ld WHERE ld.idLiquidacionReintegro=r.idLiquidacionReintegro)
        ) SELECT TOP (10) Tipo,Ubicacion,Referencia,Monto,Desde FROM Pendientes
          ORDER BY CASE WHEN Desde IS NULL THEN 1 ELSE 0 END,Desde,Id
        """;

    internal const string Conciliacion = """
        WITH Resultados AS (
          SELECT c.proveedor Proveedor,r.idRestauranteAplicado Restaurante,r.idEstadoCoincidencia,r.idEstadoPago,r.requiereValidacion,r.idEstadoRevision,
            COALESCE(p.monto,x.montoBruto,0) Monto,
            ROW_NUMBER() OVER(PARTITION BY c.proveedor,
              CASE WHEN p.idFacturaPago IS NOT NULL THEN CONCAT('I',p.idFacturaPago)
                   ELSE CONCAT('E',r.idConciliacionVentaMovimientoExterno) END
              ORDER BY c.fechaCorte DESC,c.numeroRevision DESC,c.idConciliacionVenta DESC) rn
          FROM finanzas.ConciliacionVenta c
          JOIN finanzas.ConciliacionVentaResultado r ON r.idConciliacionVenta=c.idConciliacionVenta AND r.estado=1
          LEFT JOIN finanzas.ConciliacionVentaPagoInterno p ON p.idConciliacionVentaPagoInterno=r.idConciliacionVentaPagoInterno
          LEFT JOIN finanzas.ConciliacionVentaMovimientoExterno x ON x.idConciliacionVentaMovimientoExterno=r.idConciliacionVentaMovimientoExterno
          WHERE c.idPais=@IdPais AND c.estado=1 AND c.idEstadoConciliacion=2004
            AND NOT EXISTS (SELECT 1 FROM finanzas.ConciliacionVenta nueva
              WHERE nueva.idConciliacionVentaAnterior=c.idConciliacionVenta AND nueva.estado=1 AND nueva.idEstadoConciliacion=2004)
            AND c.fechaVentaInicio<@Fin AND c.fechaVentaFin>=@Desde
            AND NOT EXISTS(SELECT 1 FROM OPENJSON(c.alcanceTiendasJson) s
              WHERE NOT EXISTS(SELECT 1 FROM OPENJSON(@Permitidos) a WHERE TRY_CONVERT(INT,a.[value])=TRY_CONVERT(INT,s.[value])))
            AND COALESCE(p.fechaNegocio,x.fechaVenta,x.fechaPagoReportada)>=@Desde
            AND COALESCE(p.fechaNegocio,x.fechaVenta,x.fechaPagoReportada)<@Fin
        ), Clasificados AS (
          SELECT Proveedor,ABS(Monto) Monto,
            CASE WHEN idEstadoCoincidencia=2304 THEN 'SIN_COBERTURA'
                 WHEN idEstadoRevision IN(2502,2503) THEN 'ATENDIDAS'
                 WHEN idEstadoPago=2402 THEN 'TRANSITO'
                 WHEN idEstadoPago IN(2401,2403) OR requiereValidacion=1 THEN 'REVISION'
                 ELSE 'CONCILIADAS' END Categoria
          FROM Resultados WHERE rn=1
            AND Restaurante IN (SELECT CONVERT(INT,[value]) FROM OPENJSON(@Restaurantes))
        ) SELECT Proveedor,Categoria,COUNT(*) Cantidad,SUM(Monto) Monto FROM Clasificados GROUP BY Proveedor,Categoria
        """;
}
