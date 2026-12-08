[CmdletBinding()]
param(
    [string]$SourceConnectionString = $env:FINANCE_SCHEMA_SOURCE_CONNECTION,
    [string]$OutputPath = (Join-Path $PSScriptRoot '..\migration\02_baseline_db_finanzas.sql')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($SourceConnectionString)) {
    throw 'Proporcione -SourceConnectionString o FINANCE_SCHEMA_SOURCE_CONNECTION.'
}

$sourceTables = @(
    @{ SourceSchema = 'finanzas'; SourceTable = 'AuditoriaFacturasSat'; TargetTable = 'AuditoriaFacturasSat' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'AuditoriaFinanciera'; TargetTable = 'AuditoriaFinanciera' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'AuditoriaIntegracion'; TargetTable = 'AuditoriaIntegracion' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'Cheque'; TargetTable = 'Cheque' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'CierreCheque'; TargetTable = 'CierreCheque' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'CierreRestaurante'; TargetTable = 'CierreRestaurante' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'CuentaContable'; TargetTable = 'CuentaContable' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'Deposito'; TargetTable = 'Deposito' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'DescripcionLiquidacion'; TargetTable = 'DescripcionLiquidacion' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'DocumentoNoFiscal'; TargetTable = 'DocumentoNoFiscal' },
    @{ SourceSchema = 'administracion'; SourceTable = 'EstadoSobre'; TargetTable = 'EstadoSobre' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'Factura'; TargetTable = 'Factura' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaDetalle'; TargetTable = 'FacturaDetalle' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaInventarioSync'; TargetTable = 'FacturaInventarioSync' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaPago'; TargetTable = 'FacturaPago' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaSat'; TargetTable = 'FacturaSat' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaSatDetalle'; TargetTable = 'FacturaSatDetalle' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'FacturaSatDetalleImpuesto'; TargetTable = 'FacturaSatDetalleImpuesto' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'IntegracionContableLote'; TargetTable = 'IntegracionContableLote' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'IntegracionContableLoteLinea'; TargetTable = 'IntegracionContableLoteLinea' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LibroVentaDetalle'; TargetTable = 'LibroVentaDetalle' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LibroVentaPeriodo'; TargetTable = 'LibroVentaPeriodo' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'Liquidacion'; TargetTable = 'Liquidacion' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionAuditoria'; TargetTable = 'LiquidacionAuditoria' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionDetalle'; TargetTable = 'LiquidacionDetalle' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionHistorialEstado'; TargetTable = 'LiquidacionHistorialEstado' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionReintegro'; TargetTable = 'LiquidacionReintegro' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionSalidaLote'; TargetTable = 'LiquidacionSalidaLote' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'LiquidacionSalidaLoteDetalle'; TargetTable = 'LiquidacionSalidaLoteDetalle' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'NotaCreditoLibroVenta'; TargetTable = 'NotaCreditoLibroVenta' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'Sobre'; TargetTable = 'Sobre' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'TipoDocumentoNoFiscal'; TargetTable = 'TipoDocumentoNoFiscal' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'TipoDocumentoSat'; TargetTable = 'TipoDocumentoSat' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'TipoGastoCuentaContable'; TargetTable = 'TipoGastoCuentaContable' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'TipoLiquidacion'; TargetTable = 'TipoLiquidacion' },
    @{ SourceSchema = 'finanzas'; SourceTable = 'UsuarioCuentaBancaria'; TargetTable = 'UsuarioCuentaBancaria' }
)

if ($sourceTables.Count -ne 36) {
    throw "La lista canónica debe contener 36 tablas y contiene $($sourceTables.Count)."
}

function Quote-Identifier([string]$Value) {
    return '[' + $Value.Replace(']', ']]') + ']'
}

function Get-SourceKey([string]$Schema, [string]$Table) {
    return "$Schema.$Table"
}

$targetBySource = @{}
foreach ($item in $sourceTables) {
    $targetBySource[(Get-SourceKey $item.SourceSchema $item.SourceTable)] = $item.TargetTable
}

$connection = [System.Data.SqlClient.SqlConnection]::new($SourceConnectionString)
$connection.Open()

function Invoke-Query([string]$Sql) {
    $command = $connection.CreateCommand()
    $command.CommandText = $Sql
    $command.CommandTimeout = 240
    $adapter = [System.Data.SqlClient.SqlDataAdapter]::new($command)
    $table = [System.Data.DataTable]::new()
    [void]$adapter.Fill($table)
    $adapter.Dispose()
    $command.Dispose()
    return ,$table
}

function Get-TargetTable([string]$SourceSchema, [string]$SourceTable) {
    $key = Get-SourceKey $SourceSchema $SourceTable
    if (-not $targetBySource.ContainsKey($key)) {
        throw "La tabla $key no pertenece al baseline."
    }

    return [string]$targetBySource[$key]
}

function Format-SqlType([System.Data.DataRow]$Column) {
    $typeName = [string]$Column.typeName
    switch ($typeName.ToLowerInvariant()) {
        { $_ -in @('varchar', 'char', 'varbinary', 'binary') } {
            $length = if ([int]$Column.max_length -eq -1) { 'max' } else { [string]$Column.max_length }
            return "$typeName($length)"
        }
        { $_ -in @('nvarchar', 'nchar') } {
            $length = if ([int]$Column.max_length -eq -1) { 'max' } else { [string]([int]$Column.max_length / 2) }
            return "$typeName($length)"
        }
        { $_ -in @('decimal', 'numeric') } {
            return "$typeName($($Column.precision),$($Column.scale))"
        }
        { $_ -in @('datetime2', 'datetimeoffset', 'time') } {
            return "$typeName($($Column.scale))"
        }
        'float' {
            return "$typeName($($Column.precision))"
        }
        default {
            return $typeName
        }
    }
}

function Format-IndexOptions([System.Data.DataRow]$Index) {
    $fillFactor = [int]$Index.fill_factor
    $options = @(
        "PAD_INDEX = $(if ([bool]$Index.is_padded) { 'ON' } else { 'OFF' })",
        "STATISTICS_NORECOMPUTE = OFF",
        "SORT_IN_TEMPDB = OFF",
        "IGNORE_DUP_KEY = $(if ([bool]$Index.ignore_dup_key) { 'ON' } else { 'OFF' })",
        "ONLINE = OFF",
        "ALLOW_ROW_LOCKS = $(if ([bool]$Index.allow_row_locks) { 'ON' } else { 'OFF' })",
        "ALLOW_PAGE_LOCKS = $(if ([bool]$Index.allow_page_locks) { 'ON' } else { 'OFF' })"
    )
    if ($fillFactor -gt 0) {
        $options += "FILLFACTOR = $fillFactor"
    }
    return 'WITH (' + ($options -join ', ') + ')'
}

try {
    $objectFilter = @"
(
    (s.name = N'finanzas' AND t.name NOT IN
        (N'Restaurante', N'PuntoVenta', N'UsuarioRestaurante', N'UsuarioRol', N'UsuarioPermiso', N'RolPermiso'))
    OR (s.name = N'administracion' AND t.name = N'EstadoSobre')
)
"@

    $tables = Invoke-Query @"
SELECT s.name AS schemaName, t.name AS tableName, t.object_id
FROM sys.tables AS t
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
WHERE $objectFilter
ORDER BY CASE WHEN s.name = N'administracion' THEN 0 ELSE 1 END, t.name;
"@

    if ($tables.Rows.Count -ne 36) {
        throw "El origen devolvió $($tables.Rows.Count) tablas; se esperaban 36."
    }

    $columns = Invoke-Query @"
SELECT
    s.name AS schemaName,
    t.name AS tableName,
    c.column_id,
    c.name AS columnName,
    ty.name AS typeName,
    c.max_length,
    c.precision,
    c.scale,
    c.is_nullable,
    c.is_identity,
    ic.seed_value,
    ic.increment_value,
    c.is_computed,
    cc.definition AS computedDefinition,
    cc.is_persisted,
    c.is_rowguidcol,
    c.is_sparse,
    c.collation_name
FROM sys.columns AS c
INNER JOIN sys.tables AS t ON t.object_id = c.object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.types AS ty
    ON ty.user_type_id = c.user_type_id
   AND ty.is_user_defined = 0
LEFT JOIN sys.identity_columns AS ic
    ON ic.object_id = c.object_id
   AND ic.column_id = c.column_id
LEFT JOIN sys.computed_columns AS cc
    ON cc.object_id = c.object_id
   AND cc.column_id = c.column_id
WHERE $objectFilter
ORDER BY s.name, t.name, c.column_id;
"@

    $defaults = Invoke-Query @"
SELECT s.name AS schemaName, t.name AS tableName, dc.name AS constraintName,
       c.name AS columnName, dc.definition
FROM sys.default_constraints AS dc
INNER JOIN sys.tables AS t ON t.object_id = dc.parent_object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.columns AS c
    ON c.object_id = dc.parent_object_id
   AND c.column_id = dc.parent_column_id
WHERE $objectFilter
ORDER BY s.name, t.name, dc.name;
"@

    $checks = Invoke-Query @"
SELECT s.name AS schemaName, t.name AS tableName, cc.name AS constraintName,
       cc.definition, cc.is_not_for_replication
FROM sys.check_constraints AS cc
INNER JOIN sys.tables AS t ON t.object_id = cc.parent_object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
WHERE $objectFilter
ORDER BY s.name, t.name, cc.name;
"@

    $keys = Invoke-Query @"
SELECT s.name AS schemaName, t.name AS tableName, kc.name AS constraintName,
       kc.type AS constraintType, i.type_desc, i.is_padded, i.ignore_dup_key,
       i.allow_row_locks, i.allow_page_locks, i.fill_factor,
       ic.key_ordinal, c.name AS columnName, ic.is_descending_key
FROM sys.key_constraints AS kc
INNER JOIN sys.tables AS t ON t.object_id = kc.parent_object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.indexes AS i
    ON i.object_id = kc.parent_object_id
   AND i.index_id = kc.unique_index_id
INNER JOIN sys.index_columns AS ic
    ON ic.object_id = i.object_id
   AND ic.index_id = i.index_id
   AND ic.key_ordinal > 0
INNER JOIN sys.columns AS c
    ON c.object_id = ic.object_id
   AND c.column_id = ic.column_id
WHERE $objectFilter
ORDER BY s.name, t.name, kc.name, ic.key_ordinal;
"@

    $indexes = Invoke-Query @"
SELECT s.name AS schemaName, t.name AS tableName, i.index_id, i.name AS indexName,
       i.type_desc, i.is_unique, i.is_padded, i.ignore_dup_key,
       i.allow_row_locks, i.allow_page_locks, i.fill_factor,
       i.has_filter, i.filter_definition, ic.key_ordinal, ic.is_included_column,
       ic.index_column_id, c.name AS columnName, ic.is_descending_key
FROM sys.indexes AS i
INNER JOIN sys.tables AS t ON t.object_id = i.object_id
INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
INNER JOIN sys.index_columns AS ic
    ON ic.object_id = i.object_id
   AND ic.index_id = i.index_id
INNER JOIN sys.columns AS c
    ON c.object_id = ic.object_id
   AND c.column_id = ic.column_id
WHERE $objectFilter
  AND i.index_id > 0
  AND i.is_primary_key = 0
  AND i.is_unique_constraint = 0
  AND i.is_hypothetical = 0
  AND i.is_disabled = 0
  AND i.type IN (1, 2)
ORDER BY s.name, t.name, i.index_id, ic.index_column_id;
"@

    $foreignKeys = Invoke-Query @"
SELECT
    fk.object_id AS foreignKeyId,
    fk.name AS constraintName,
    so.name AS sourceSchema,
    sto.name AS sourceTable,
    sc.name AS sourceColumn,
    ro.name AS referencedSchema,
    rto.name AS referencedTable,
    rc.name AS referencedColumn,
    fkc.constraint_column_id,
    fk.delete_referential_action_desc,
    fk.update_referential_action_desc,
    fk.is_not_for_replication
FROM sys.foreign_keys AS fk
INNER JOIN sys.foreign_key_columns AS fkc
    ON fkc.constraint_object_id = fk.object_id
INNER JOIN sys.tables AS sto ON sto.object_id = fk.parent_object_id
INNER JOIN sys.schemas AS so ON so.schema_id = sto.schema_id
INNER JOIN sys.columns AS sc
    ON sc.object_id = fkc.parent_object_id
   AND sc.column_id = fkc.parent_column_id
INNER JOIN sys.tables AS rto ON rto.object_id = fk.referenced_object_id
INNER JOIN sys.schemas AS ro ON ro.schema_id = rto.schema_id
INNER JOIN sys.columns AS rc
    ON rc.object_id = fkc.referenced_object_id
   AND rc.column_id = fkc.referenced_column_id
WHERE
    (
        (so.name = N'finanzas' AND sto.name NOT IN
            (N'Restaurante', N'PuntoVenta', N'UsuarioRestaurante', N'UsuarioRol', N'UsuarioPermiso', N'RolPermiso'))
        OR (so.name = N'administracion' AND sto.name = N'EstadoSobre')
    )
ORDER BY fk.object_id, fkc.constraint_column_id;
"@

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('/*')
    $lines.Add('    Baseline estructural de db_finanzas.')
    $lines.Add('    Generado desde db_bellconnect_gt_dev mediante Generate-FinanceBaseline.ps1.')
    $lines.Add('    No contiene datos, procedimientos, triggers ni FK hacia Administración.')
    $lines.Add('*/')
    $lines.Add('SET NOCOUNT ON;')
    $lines.Add('SET XACT_ABORT ON;')
    $lines.Add('')
    $lines.Add("IF DB_NAME() <> N'db_finanzas'")
    $lines.Add("    THROW 50000, 'Este baseline solo puede ejecutarse en db_finanzas.', 1;")
    $lines.Add('')
    $lines.Add('IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)')
    $lines.Add("    THROW 50001, 'db_finanzas debe estar vacía antes de ejecutar el baseline.', 1;")
    $lines.Add('')
    $lines.Add('BEGIN TRY')
    $lines.Add('    BEGIN TRANSACTION;')
    $lines.Add('')
    $lines.Add("    IF SCHEMA_ID(N'finanzas') IS NULL")
    $lines.Add("        EXEC(N'CREATE SCHEMA [finanzas] AUTHORIZATION [dbo];');")

    foreach ($tableRow in $tables.Rows) {
        $sourceSchema = [string]$tableRow.schemaName
        $sourceTable = [string]$tableRow.tableName
        $targetTable = Get-TargetTable $sourceSchema $sourceTable
        $tableColumns = @($columns.Rows | Where-Object {
            $_.schemaName -eq $sourceSchema -and $_.tableName -eq $sourceTable
        })

        $lines.Add('')
        $lines.Add("    CREATE TABLE [finanzas].$(Quote-Identifier $targetTable)")
        $lines.Add('    (')
        for ($index = 0; $index -lt $tableColumns.Count; $index++) {
            $column = $tableColumns[$index]
            if ([bool]$column.is_computed) {
                $definition = "$(Quote-Identifier ([string]$column.columnName)) AS $($column.computedDefinition)"
                if ([bool]$column.is_persisted) { $definition += ' PERSISTED' }
            }
            else {
                $definition = "$(Quote-Identifier ([string]$column.columnName)) $(Format-SqlType $column)"
                if (-not [DBNull]::Value.Equals($column.collation_name)) {
                    $collation = [string]$column.collation_name
                    if ($collation -notmatch '^[A-Za-z0-9_]+$') {
                        throw "La colación '$collation' contiene caracteres no admitidos."
                    }
                    $definition += " COLLATE $collation"
                }
                if ([bool]$column.is_rowguidcol) { $definition += ' ROWGUIDCOL' }
                if ([bool]$column.is_sparse) { $definition += ' SPARSE' }
                if ([bool]$column.is_identity) {
                    $definition += " IDENTITY($($column.seed_value),$($column.increment_value))"
                }
                $definition += if ([bool]$column.is_nullable) { ' NULL' } else { ' NOT NULL' }
            }

            $suffix = if ($index -lt $tableColumns.Count - 1) { ',' } else { '' }
            $lines.Add("        $definition$suffix")
        }
        $lines.Add('    );')
    }

    $lines.Add('')
    $lines.Add('    /* DEFAULT constraints. */')
    foreach ($row in $defaults.Rows) {
        $targetTable = Get-TargetTable ([string]$row.schemaName) ([string]$row.tableName)
        $lines.Add("    ALTER TABLE [finanzas].$(Quote-Identifier $targetTable) ADD CONSTRAINT $(Quote-Identifier ([string]$row.constraintName)) DEFAULT $($row.definition) FOR $(Quote-Identifier ([string]$row.columnName));")
    }

    $lines.Add('')
    $lines.Add('    /* CHECK constraints. */')
    foreach ($row in $checks.Rows) {
        $targetTable = Get-TargetTable ([string]$row.schemaName) ([string]$row.tableName)
        $notForReplication = if ([bool]$row.is_not_for_replication) { ' NOT FOR REPLICATION' } else { '' }
        $lines.Add("    ALTER TABLE [finanzas].$(Quote-Identifier $targetTable) WITH CHECK ADD CONSTRAINT $(Quote-Identifier ([string]$row.constraintName)) CHECK$notForReplication $($row.definition);")
    }

    $lines.Add('')
    $lines.Add('    /* PRIMARY KEY and UNIQUE constraints. */')
    foreach ($group in ($keys.Rows | Group-Object { "$($_.schemaName)|$($_.tableName)|$($_.constraintName)" })) {
        $rows = @($group.Group | Sort-Object { [int]$_.key_ordinal })
        $first = $rows[0]
        $targetTable = Get-TargetTable ([string]$first.schemaName) ([string]$first.tableName)
        $constraintType = if ([string]$first.constraintType -eq 'PK') { 'PRIMARY KEY' } else { 'UNIQUE' }
        $indexType = if ([string]$first.type_desc -eq 'CLUSTERED') { 'CLUSTERED' } else { 'NONCLUSTERED' }
        $keyColumns = ($rows | ForEach-Object {
            "$(Quote-Identifier ([string]$_.columnName)) $(if ([bool]$_.is_descending_key) { 'DESC' } else { 'ASC' })"
        }) -join ', '
        $options = Format-IndexOptions $first
        $lines.Add("    ALTER TABLE [finanzas].$(Quote-Identifier $targetTable) ADD CONSTRAINT $(Quote-Identifier ([string]$first.constraintName)) $constraintType $indexType ($keyColumns) $options;")
    }

    $lines.Add('')
    $lines.Add('    /* Secondary indexes. */')
    foreach ($group in ($indexes.Rows | Group-Object { "$($_.schemaName)|$($_.tableName)|$($_.index_id)" })) {
        $rows = @($group.Group | Sort-Object { [int]$_.index_column_id })
        $first = $rows[0]
        $targetTable = Get-TargetTable ([string]$first.schemaName) ([string]$first.tableName)
        $unique = if ([bool]$first.is_unique) { 'UNIQUE ' } else { '' }
        $indexType = if ([string]$first.type_desc -eq 'CLUSTERED') { 'CLUSTERED' } else { 'NONCLUSTERED' }
        $keyColumns = (@($rows | Where-Object { -not [bool]$_.is_included_column } | Sort-Object { [int]$_.key_ordinal } | ForEach-Object {
            "$(Quote-Identifier ([string]$_.columnName)) $(if ([bool]$_.is_descending_key) { 'DESC' } else { 'ASC' })"
        })) -join ', '
        $included = @($rows | Where-Object { [bool]$_.is_included_column } | ForEach-Object {
            Quote-Identifier ([string]$_.columnName)
        })
        $includeClause = if ($included.Count -gt 0) { ' INCLUDE (' + ($included -join ', ') + ')' } else { '' }
        $filterClause = if ([bool]$first.has_filter) { " WHERE $($first.filter_definition)" } else { '' }
        $options = Format-IndexOptions $first
        $lines.Add("    CREATE $unique$indexType INDEX $(Quote-Identifier ([string]$first.indexName)) ON [finanzas].$(Quote-Identifier $targetTable) ($keyColumns)$includeClause$filterClause $options;")
    }

    $lines.Add('')
    $lines.Add('    /* Internal foreign keys only. */')
    $internalForeignKeyCount = 0
    foreach ($group in ($foreignKeys.Rows | Group-Object foreignKeyId)) {
        $rows = @($group.Group | Sort-Object { [int]$_.constraint_column_id })
        $first = $rows[0]
        $sourceKey = Get-SourceKey ([string]$first.sourceSchema) ([string]$first.sourceTable)
        $referencedKey = Get-SourceKey ([string]$first.referencedSchema) ([string]$first.referencedTable)
        if (-not $targetBySource.ContainsKey($sourceKey) -or -not $targetBySource.ContainsKey($referencedKey)) {
            continue
        }

        $internalForeignKeyCount++
        $sourceTargetTable = [string]$targetBySource[$sourceKey]
        $referencedTargetTable = [string]$targetBySource[$referencedKey]
        $sourceColumns = (($rows | ForEach-Object { Quote-Identifier ([string]$_.sourceColumn) }) -join ', ')
        $referencedColumns = (($rows | ForEach-Object { Quote-Identifier ([string]$_.referencedColumn) }) -join ', ')
        $notForReplication = if ([bool]$first.is_not_for_replication) { ' NOT FOR REPLICATION' } else { '' }
        $deleteAction = ([string]$first.delete_referential_action_desc).Replace('_', ' ')
        $updateAction = ([string]$first.update_referential_action_desc).Replace('_', ' ')
        $actions = ''
        if ($deleteAction -ne 'NO ACTION') { $actions += " ON DELETE $deleteAction" }
        if ($updateAction -ne 'NO ACTION') { $actions += " ON UPDATE $updateAction" }
        $lines.Add("    ALTER TABLE [finanzas].$(Quote-Identifier $sourceTargetTable) WITH CHECK ADD CONSTRAINT $(Quote-Identifier ([string]$first.constraintName)) FOREIGN KEY$notForReplication ($sourceColumns) REFERENCES [finanzas].$(Quote-Identifier $referencedTargetTable) ($referencedColumns)$actions;")
    }

    if ($internalForeignKeyCount -ne 33) {
        throw "Se generaron $internalForeignKeyCount FK internas; se esperaban 33."
    }

    $lines.Add('')
    $lines.Add('    COMMIT TRANSACTION;')
    $lines.Add('END TRY')
    $lines.Add('BEGIN CATCH')
    $lines.Add('    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;')
    $lines.Add('    THROW;')
    $lines.Add('END CATCH;')
    $lines.Add('')

    $resolvedOutput = [System.IO.Path]::GetFullPath($OutputPath)
    $outputDirectory = [System.IO.Path]::GetDirectoryName($resolvedOutput)
    if (-not [System.IO.Directory]::Exists($outputDirectory)) {
        [void][System.IO.Directory]::CreateDirectory($outputDirectory)
    }
    [System.IO.File]::WriteAllLines(
        $resolvedOutput,
        $lines,
        [System.Text.UTF8Encoding]::new($false)
    )

    Write-Output "baseline=$resolvedOutput"
    Write-Output "tables=$($tables.Rows.Count)"
    Write-Output "columns=$($columns.Rows.Count)"
    Write-Output "defaults=$($defaults.Rows.Count)"
    Write-Output "checks=$($checks.Rows.Count)"
    Write-Output "key_constraints=$(($keys.Rows | Group-Object constraintName).Count)"
    $secondaryIndexCount = ($indexes.Rows | Group-Object {
        "$($_.schemaName)|$($_.tableName)|$($_.index_id)"
    }).Count
    Write-Output "secondary_indexes=$secondaryIndexCount"
    Write-Output "internal_foreign_keys=$internalForeignKeyCount"
}
finally {
    $connection.Dispose()
}
