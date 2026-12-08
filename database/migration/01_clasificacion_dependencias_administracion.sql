/*
    Clasificación de dependencias de Finanzas por propiedad definitiva.
    Origen permitido: db_bellconnect_gt_dev.

    Script de solo lectura. No crea ni modifica objetos permanentes.
*/
SET NOCOUNT ON;
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

IF DB_NAME() <> N'db_bellconnect_gt_dev'
    THROW 50000, 'Este análisis solo puede ejecutarse en db_bellconnect_gt_dev.', 1;

DECLARE @TablasFinanzas TABLE
(
    esquemaOrigen sysname NOT NULL,
    tablaOrigen sysname NOT NULL,
    esquemaDestino sysname NOT NULL,
    tablaDestino sysname NOT NULL,
    PRIMARY KEY (esquemaOrigen, tablaOrigen)
);

INSERT @TablasFinanzas
(
    esquemaOrigen,
    tablaOrigen,
    esquemaDestino,
    tablaDestino
)
VALUES
    (N'finanzas', N'AuditoriaFacturasSat', N'finanzas', N'AuditoriaFacturasSat'),
    (N'finanzas', N'AuditoriaFinanciera', N'finanzas', N'AuditoriaFinanciera'),
    (N'finanzas', N'AuditoriaIntegracion', N'finanzas', N'AuditoriaIntegracion'),
    (N'finanzas', N'Cheque', N'finanzas', N'Cheque'),
    (N'finanzas', N'CierreCheque', N'finanzas', N'CierreCheque'),
    (N'finanzas', N'CierreRestaurante', N'finanzas', N'CierreRestaurante'),
    (N'finanzas', N'CuentaContable', N'finanzas', N'CuentaContable'),
    (N'finanzas', N'Deposito', N'finanzas', N'Deposito'),
    (N'finanzas', N'DescripcionLiquidacion', N'finanzas', N'DescripcionLiquidacion'),
    (N'finanzas', N'DocumentoNoFiscal', N'finanzas', N'DocumentoNoFiscal'),
    (N'administracion', N'EstadoSobre', N'finanzas', N'EstadoSobre'),
    (N'finanzas', N'Factura', N'finanzas', N'Factura'),
    (N'finanzas', N'FacturaDetalle', N'finanzas', N'FacturaDetalle'),
    (N'finanzas', N'FacturaInventarioSync', N'finanzas', N'FacturaInventarioSync'),
    (N'finanzas', N'FacturaPago', N'finanzas', N'FacturaPago'),
    (N'finanzas', N'FacturaSat', N'finanzas', N'FacturaSat'),
    (N'finanzas', N'FacturaSatDetalle', N'finanzas', N'FacturaSatDetalle'),
    (N'finanzas', N'FacturaSatDetalleImpuesto', N'finanzas', N'FacturaSatDetalleImpuesto'),
    (N'finanzas', N'IntegracionContableLote', N'finanzas', N'IntegracionContableLote'),
    (N'finanzas', N'IntegracionContableLoteLinea', N'finanzas', N'IntegracionContableLoteLinea'),
    (N'finanzas', N'LibroVentaDetalle', N'finanzas', N'LibroVentaDetalle'),
    (N'finanzas', N'LibroVentaPeriodo', N'finanzas', N'LibroVentaPeriodo'),
    (N'finanzas', N'Liquidacion', N'finanzas', N'Liquidacion'),
    (N'finanzas', N'LiquidacionAuditoria', N'finanzas', N'LiquidacionAuditoria'),
    (N'finanzas', N'LiquidacionDetalle', N'finanzas', N'LiquidacionDetalle'),
    (N'finanzas', N'LiquidacionHistorialEstado', N'finanzas', N'LiquidacionHistorialEstado'),
    (N'finanzas', N'LiquidacionReintegro', N'finanzas', N'LiquidacionReintegro'),
    (N'finanzas', N'LiquidacionSalidaLote', N'finanzas', N'LiquidacionSalidaLote'),
    (N'finanzas', N'LiquidacionSalidaLoteDetalle', N'finanzas', N'LiquidacionSalidaLoteDetalle'),
    (N'finanzas', N'NotaCreditoLibroVenta', N'finanzas', N'NotaCreditoLibroVenta'),
    (N'finanzas', N'Sobre', N'finanzas', N'Sobre'),
    (N'finanzas', N'TipoDocumentoNoFiscal', N'finanzas', N'TipoDocumentoNoFiscal'),
    (N'finanzas', N'TipoDocumentoSat', N'finanzas', N'TipoDocumentoSat'),
    (N'finanzas', N'TipoGastoCuentaContable', N'finanzas', N'TipoGastoCuentaContable'),
    (N'finanzas', N'TipoLiquidacion', N'finanzas', N'TipoLiquidacion'),
    (N'finanzas', N'UsuarioCuentaBancaria', N'finanzas', N'UsuarioCuentaBancaria');

IF (SELECT COUNT(*) FROM @TablasFinanzas) <> 36
    THROW 50001, 'La lista canónica debe contener exactamente 36 tablas.', 1;

/* Resumen de FK por propiedad definitiva. */
;WITH Relaciones AS
(
    SELECT
        fk.object_id,
        destino.tablaOrigen AS tablaFinancieraDestino
    FROM sys.foreign_keys AS fk
    INNER JOIN @TablasFinanzas AS origen
        ON origen.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.parent_object_id)
       AND origen.tablaOrigen = OBJECT_NAME(fk.parent_object_id)
    LEFT JOIN @TablasFinanzas AS destino
        ON destino.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.referenced_object_id)
       AND destino.tablaOrigen = OBJECT_NAME(fk.referenced_object_id)
)
SELECT
    CASE WHEN tablaFinancieraDestino IS NULL THEN N'EXTERNA' ELSE N'INTERNA' END AS clasificacion,
    COUNT(*) AS cantidad
FROM Relaciones
GROUP BY CASE WHEN tablaFinancieraDestino IS NULL THEN N'EXTERNA' ELSE N'INTERNA' END
ORDER BY clasificacion;

/* Detalle reproducible de las FK externas y sus columnas. */
SELECT
    fk.name AS constraintName,
    OBJECT_SCHEMA_NAME(fk.parent_object_id) AS esquemaOrigen,
    OBJECT_NAME(fk.parent_object_id) AS tablaOrigen,
    columnaOrigen.name AS columnaOrigen,
    OBJECT_SCHEMA_NAME(fk.referenced_object_id) AS esquemaDestino,
    OBJECT_NAME(fk.referenced_object_id) AS tablaDestino,
    columnaDestino.name AS columnaDestino
FROM sys.foreign_keys AS fk
INNER JOIN @TablasFinanzas AS origen
    ON origen.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.parent_object_id)
   AND origen.tablaOrigen = OBJECT_NAME(fk.parent_object_id)
LEFT JOIN @TablasFinanzas AS destino
    ON destino.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.referenced_object_id)
   AND destino.tablaOrigen = OBJECT_NAME(fk.referenced_object_id)
INNER JOIN sys.foreign_key_columns AS fkc
    ON fkc.constraint_object_id = fk.object_id
INNER JOIN sys.columns AS columnaOrigen
    ON columnaOrigen.object_id = fkc.parent_object_id
   AND columnaOrigen.column_id = fkc.parent_column_id
INNER JOIN sys.columns AS columnaDestino
    ON columnaDestino.object_id = fkc.referenced_object_id
   AND columnaDestino.column_id = fkc.referenced_column_id
WHERE destino.tablaOrigen IS NULL
ORDER BY
    esquemaDestino,
    tablaDestino,
    tablaOrigen,
    fkc.constraint_column_id;

/* Totales por entidad administrativa. */
SELECT
    OBJECT_SCHEMA_NAME(fk.referenced_object_id) AS esquemaDestino,
    OBJECT_NAME(fk.referenced_object_id) AS tablaDestino,
    COUNT(*) AS cantidadFk
FROM sys.foreign_keys AS fk
INNER JOIN @TablasFinanzas AS origen
    ON origen.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.parent_object_id)
   AND origen.tablaOrigen = OBJECT_NAME(fk.parent_object_id)
LEFT JOIN @TablasFinanzas AS destino
    ON destino.esquemaOrigen = OBJECT_SCHEMA_NAME(fk.referenced_object_id)
   AND destino.tablaOrigen = OBJECT_NAME(fk.referenced_object_id)
WHERE destino.tablaOrigen IS NULL
GROUP BY
    OBJECT_SCHEMA_NAME(fk.referenced_object_id),
    OBJECT_NAME(fk.referenced_object_id)
ORDER BY cantidadFk DESC, esquemaDestino, tablaDestino;

/* Dependencias SQL declaradas hacia otros esquemas en el origen. */
SELECT
    OBJECT_SCHEMA_NAME(d.referencing_id) AS esquemaModulo,
    OBJECT_NAME(d.referencing_id) AS modulo,
    objeto.type_desc AS tipoModulo,
    COALESCE(d.referenced_schema_name, OBJECT_SCHEMA_NAME(d.referenced_id)) AS esquemaReferenciado,
    COALESCE(d.referenced_entity_name, OBJECT_NAME(d.referenced_id)) AS entidadReferenciada
FROM sys.sql_expression_dependencies AS d
INNER JOIN sys.objects AS objeto
    ON objeto.object_id = d.referencing_id
WHERE OBJECT_SCHEMA_NAME(d.referencing_id) = N'finanzas'
  AND COALESCE(d.referenced_schema_name, OBJECT_SCHEMA_NAME(d.referenced_id)) <> N'finanzas'
GROUP BY
    d.referencing_id,
    objeto.type_desc,
    COALESCE(d.referenced_schema_name, OBJECT_SCHEMA_NAME(d.referenced_id)),
    COALESCE(d.referenced_entity_name, OBJECT_NAME(d.referenced_id))
ORDER BY esquemaReferenciado, entidadReferenciada, modulo;
