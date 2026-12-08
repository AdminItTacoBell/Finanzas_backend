/*
    Inventario de solo lectura para extraer Finanzas del ERP.
    Origen permitido: db_bellconnect_gt_dev.

    No crea ni modifica objetos permanentes. Las cantidades de filas se toman
    de metadatos para evitar COUNT(*) y bloqueos sobre tablas operativas.
*/
SET NOCOUNT ON;
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

IF DB_NAME() <> N'db_bellconnect_gt_dev'
    THROW 50000, 'Este inventario solo puede ejecutarse en db_bellconnect_gt_dev.', 1;

IF SCHEMA_ID(N'finanzas') IS NULL
    THROW 50001, 'No existe el esquema finanzas en la base origen.', 1;

/* 1. Resumen de objetos por esquema y tipo. */
SELECT
    s.name AS esquema,
    o.type_desc AS tipoObjeto,
    COUNT_BIG(*) AS cantidad
FROM sys.objects AS o
INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
WHERE o.is_ms_shipped = 0
  AND (
      s.name = N'finanzas'
      OR EXISTS (
          SELECT 1
          FROM sys.sql_expression_dependencies AS d
          WHERE d.referencing_id = o.object_id
            AND d.referenced_schema_name = N'finanzas'
      )
  )
GROUP BY s.name, o.type_desc
ORDER BY s.name, o.type_desc;

/* 2. Tablas, filas aproximadas, tamaño e indicadores especiales. */
;WITH Filas AS (
    SELECT
        p.object_id,
        SUM(p.rows) AS filas
    FROM sys.partitions AS p
    WHERE p.index_id IN (0, 1)
    GROUP BY p.object_id
), Tamano AS (
    SELECT
        p.object_id,
        SUM(a.total_pages) AS paginasReservadas,
        SUM(a.used_pages) AS paginasUsadas
    FROM sys.partitions AS p
    INNER JOIN sys.allocation_units AS a ON a.container_id = p.partition_id
    GROUP BY p.object_id
)
SELECT
    t.object_id AS idObjeto,
    s.name AS esquema,
    t.name AS tabla,
    COALESCE(f.filas, 0) AS filas,
    CAST(COALESCE(z.paginasReservadas, 0) * 8.0 / 1024 AS decimal(18, 2)) AS reservadoMb,
    CAST(COALESCE(z.paginasUsadas, 0) * 8.0 / 1024 AS decimal(18, 2)) AS usadoMb,
    CAST(CASE WHEN EXISTS (
        SELECT 1 FROM sys.identity_columns AS ic WHERE ic.object_id = t.object_id
    ) THEN 1 ELSE 0 END AS bit) AS tieneIdentity,
    t.temporal_type_desc AS tipoTemporal,
    t.is_memory_optimized AS memoriaOptimizada
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
LEFT JOIN Filas AS f ON f.object_id = t.object_id
LEFT JOIN Tamano AS z ON z.object_id = t.object_id
WHERE s.name = N'finanzas'
ORDER BY reservadoMb DESC, t.name;

/* 3. Columnas y propiedades necesarias para reproducir el DDL. */
SELECT
    s.name AS esquema,
    t.name AS tabla,
    c.column_id AS ordenColumna,
    c.name AS columna,
    ty.name AS tipoDato,
    CASE
        WHEN ty.name IN (N'nchar', N'nvarchar') AND c.max_length > 0 THEN c.max_length / 2
        ELSE c.max_length
    END AS longitud,
    c.precision AS precisionNumero,
    c.scale AS escala,
    c.is_nullable AS permiteNull,
    c.is_identity AS esIdentity,
    c.is_computed AS esCalculada,
    dc.definition AS valorDefault,
    cc.definition AS definicionCalculada,
    c.collation_name AS intercalacion
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.columns AS c ON c.object_id = t.object_id
INNER JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
LEFT JOIN sys.default_constraints AS dc ON dc.object_id = c.default_object_id
LEFT JOIN sys.computed_columns AS cc
    ON cc.object_id = c.object_id
   AND cc.column_id = c.column_id
WHERE s.name = N'finanzas'
ORDER BY t.name, c.column_id;

/* 4. PK, restricciones UNIQUE y sus columnas. */
SELECT
    s.name AS esquema,
    t.name AS tabla,
    kc.name AS restriccion,
    kc.type_desc AS tipoRestriccion,
    ic.key_ordinal AS ordenColumna,
    c.name AS columna,
    ic.is_descending_key AS descendente
FROM sys.key_constraints AS kc
INNER JOIN sys.tables AS t ON t.object_id = kc.parent_object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.index_columns AS ic
    ON ic.object_id = t.object_id
   AND ic.index_id = kc.unique_index_id
INNER JOIN sys.columns AS c
    ON c.object_id = ic.object_id
   AND c.column_id = ic.column_id
WHERE s.name = N'finanzas'
ORDER BY t.name, kc.type_desc, kc.name, ic.key_ordinal;

/* 5. FK internas y dependencias físicas hacia otros esquemas. */
SELECT
    fk.name AS relacion,
    sp.name AS esquemaOrigen,
    tp.name AS tablaOrigen,
    cp.name AS columnaOrigen,
    sr.name AS esquemaDestino,
    tr.name AS tablaDestino,
    cr.name AS columnaDestino,
    fkc.constraint_column_id AS ordenColumna,
    fk.delete_referential_action_desc AS accionEliminar,
    fk.update_referential_action_desc AS accionActualizar,
    fk.is_disabled AS deshabilitada,
    fk.is_not_trusted AS noConfiable
FROM sys.foreign_keys AS fk
INNER JOIN sys.foreign_key_columns AS fkc ON fkc.constraint_object_id = fk.object_id
INNER JOIN sys.tables AS tp ON tp.object_id = fk.parent_object_id
INNER JOIN sys.schemas AS sp ON sp.schema_id = tp.schema_id
INNER JOIN sys.columns AS cp
    ON cp.object_id = tp.object_id
   AND cp.column_id = fkc.parent_column_id
INNER JOIN sys.tables AS tr ON tr.object_id = fk.referenced_object_id
INNER JOIN sys.schemas AS sr ON sr.schema_id = tr.schema_id
INNER JOIN sys.columns AS cr
    ON cr.object_id = tr.object_id
   AND cr.column_id = fkc.referenced_column_id
WHERE sp.name = N'finanzas' OR sr.name = N'finanzas'
ORDER BY esquemaOrigen, tablaOrigen, relacion, fkc.constraint_column_id;

/* 6. Índices no representados por PK/UNIQUE constraints. */
SELECT
    s.name AS esquema,
    t.name AS tabla,
    i.name AS indice,
    i.type_desc AS tipoIndice,
    i.is_unique AS unico,
    i.has_filter AS tieneFiltro,
    i.filter_definition AS filtro,
    ic.key_ordinal AS ordenLlave,
    ic.is_included_column AS incluida,
    c.name AS columna,
    ic.is_descending_key AS descendente,
    i.is_disabled AS deshabilitado
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.indexes AS i ON i.object_id = t.object_id
INNER JOIN sys.index_columns AS ic
    ON ic.object_id = i.object_id
   AND ic.index_id = i.index_id
INNER JOIN sys.columns AS c
    ON c.object_id = ic.object_id
   AND c.column_id = ic.column_id
WHERE s.name = N'finanzas'
  AND i.index_id > 0
  AND i.is_hypothetical = 0
  AND i.is_primary_key = 0
  AND i.is_unique_constraint = 0
ORDER BY t.name, i.name, ic.is_included_column, ic.key_ordinal, ic.index_column_id;

/* 7. CHECK constraints. */
SELECT
    s.name AS esquema,
    t.name AS tabla,
    cc.name AS restriccion,
    cc.definition AS definicion,
    cc.is_disabled AS deshabilitada,
    cc.is_not_trusted AS noConfiable
FROM sys.check_constraints AS cc
INNER JOIN sys.tables AS t ON t.object_id = cc.parent_object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
WHERE s.name = N'finanzas'
ORDER BY t.name, cc.name;

/* 8. Módulos propios de Finanzas y módulos externos que dependen de Finanzas. */
SELECT DISTINCT
    sr.name AS esquemaReferenciador,
    obr.name AS objetoReferenciador,
    obr.type_desc AS tipoReferenciador,
    d.referenced_database_name AS baseReferenciada,
    d.referenced_schema_name AS esquemaReferenciado,
    d.referenced_entity_name AS objetoReferenciado,
    ore.type_desc AS tipoReferenciado
FROM sys.sql_expression_dependencies AS d
INNER JOIN sys.objects AS obr ON obr.object_id = d.referencing_id
INNER JOIN sys.schemas AS sr ON sr.schema_id = obr.schema_id
LEFT JOIN sys.objects AS ore ON ore.object_id = d.referenced_id
WHERE obr.is_ms_shipped = 0
  AND (
      sr.name = N'finanzas'
      OR d.referenced_schema_name = N'finanzas'
  )
ORDER BY esquemaReferenciador, objetoReferenciador, baseReferenciada,
         esquemaReferenciado, objetoReferenciado;

/* 9. Dependencias externas directas de módulos del esquema Finanzas. */
SELECT DISTINCT
    sr.name AS esquemaReferenciador,
    obr.name AS objetoReferenciador,
    obr.type_desc AS tipoReferenciador,
    d.referenced_server_name AS servidorExterno,
    d.referenced_database_name AS baseExterna,
    d.referenced_schema_name AS esquemaExterno,
    d.referenced_entity_name AS objetoExterno
FROM sys.sql_expression_dependencies AS d
INNER JOIN sys.objects AS obr ON obr.object_id = d.referencing_id
INNER JOIN sys.schemas AS sr ON sr.schema_id = obr.schema_id
WHERE sr.name = N'finanzas'
  AND (
      d.referenced_server_name IS NOT NULL
      OR d.referenced_database_name IS NOT NULL
      OR ISNULL(d.referenced_schema_name, N'') <> N'finanzas'
  )
ORDER BY objetoReferenciador, baseExterna, esquemaExterno, objetoExterno;

/* 10. Objetos programables del esquema Finanzas. */
SELECT
    s.name AS esquema,
    o.name AS objeto,
    o.type_desc AS tipoObjeto,
    o.create_date AS fechaCreacion,
    o.modify_date AS fechaModificacion,
    LEN(sm.definition) AS longitudDefinicion,
    CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varbinary(max), sm.definition)), 2) AS hashDefinicion
FROM sys.objects AS o
INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
LEFT JOIN sys.sql_modules AS sm ON sm.object_id = o.object_id
WHERE s.name = N'finanzas'
  AND o.type IN (N'P', N'V', N'FN', N'IF', N'TF', N'TR')
ORDER BY o.type_desc, o.name;

/* 11. Triggers asociados a tablas financieras, incluso si usan otro esquema. */
SELECT
    st.name AS esquemaTabla,
    t.name AS tabla,
    so.name AS esquemaTrigger,
    tr.name AS triggerNombre,
    tr.is_disabled AS deshabilitado,
    tr.is_instead_of_trigger AS insteadOf,
    LEN(sm.definition) AS longitudDefinicion
FROM sys.triggers AS tr
INNER JOIN sys.tables AS t ON t.object_id = tr.parent_id
INNER JOIN sys.schemas AS st ON st.schema_id = t.schema_id
INNER JOIN sys.objects AS ot ON ot.object_id = tr.object_id
INNER JOIN sys.schemas AS so ON so.schema_id = ot.schema_id
LEFT JOIN sys.sql_modules AS sm ON sm.object_id = tr.object_id
WHERE st.name = N'finanzas'
ORDER BY t.name, tr.name;

/* 12. Secuencias y sinónimos del esquema Finanzas. */
SELECT
    s.name AS esquema,
    seq.name AS secuencia,
    TYPE_NAME(seq.user_type_id) AS tipoDato,
    seq.start_value AS valorInicial,
    seq.increment AS incremento,
    seq.minimum_value AS minimo,
    seq.maximum_value AS maximo,
    seq.is_cycling AS ciclica
FROM sys.sequences AS seq
INNER JOIN sys.schemas AS s ON s.schema_id = seq.schema_id
WHERE s.name = N'finanzas'
ORDER BY seq.name;

SELECT
    s.name AS esquema,
    sn.name AS sinonimo,
    sn.base_object_name AS objetoBase
FROM sys.synonyms AS sn
INNER JOIN sys.schemas AS s ON s.schema_id = sn.schema_id
WHERE s.name = N'finanzas'
ORDER BY sn.name;
