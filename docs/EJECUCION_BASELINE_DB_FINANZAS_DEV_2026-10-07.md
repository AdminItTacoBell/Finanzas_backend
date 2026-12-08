# Ejecución del baseline de `db_finanzas` en Desarrollo

Fecha: 2026-10-07  
Ambiente: Desarrollo  
Destino: `db_finanzas`  
Origen estructural: `db_bellconnect_gt_dev`

## Alcance ejecutado

Se creó de forma controlada el esquema propietario de Finanzas en una base
destino vacía. El baseline contiene exclusivamente estructura:

- Esquema `finanzas`.
- 36 tablas propietarias.
- Columnas, identidades y colaciones.
- PK y restricciones UNIQUE.
- DEFAULT y CHECK constraints.
- Índices secundarios, incluidos índices filtrados.
- Solamente FK internas entre tablas propietarias.

No se migraron datos, procedimientos almacenados, triggers, vistas, jobs ni
proyecciones administrativas en esta etapa.

## Controles previos

- `db_finanzas` tenía cero tablas.
- La cuenta de ejecución tenía permisos para crear esquema, tablas y
  restricciones.
- El script contiene una guarda que impide ejecutarlo fuera de `db_finanzas`.
- El script cancela si la base ya contiene tablas de usuario.
- Toda la creación se ejecuta con `XACT_ABORT` y una transacción con rollback
  automático ante error.
- Se confirmó que no existen referencias a los seis objetos administrativos de
  esquema heredado ni a objetos de `administracion` o `inventario`.

## Prueba revertible

Antes de la aplicación definitiva se ejecutó el baseline completo dentro de una
transacción externa. El resultado temporal fue:

| Validación | Resultado |
|---|---:|
| Tablas | 36 |
| FK internas | 33 |
| Índices secundarios | 74 |

La transacción fue revertida y la base volvió a quedar vacía antes de la
ejecución definitiva.

## Resultado persistido

| Objeto | Cantidad |
|---|---:|
| Tablas | 36 |
| Columnas | 519 |
| PK | 36 |
| UNIQUE constraints | 5 |
| DEFAULT constraints | 58 |
| CHECK constraints | 34 |
| Índices secundarios | 74 |
| FK internas | 33 |
| FK externas | 0 |
| FK deshabilitadas o no confiables | 0 |
| Filas | 0 |

`DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS` terminó sin violaciones.

## Artefactos

- Generador: `database/tools/Generate-FinanceBaseline.ps1`
- Baseline estático ejecutado: `database/migration/02_baseline_db_finanzas.sql`
- Clasificación previa: `docs/CLASIFICACION_DEPENDENCIAS_ADMINISTRACION_2026-10-07.md`

## Estado y siguiente paso

El paso de creación estructural queda completado en Desarrollo. La base sigue
sin datos y ningún backend fue redirigido hacia ella.

Antes de migrar datos se debe preparar el orden de carga, el tratamiento de
identidades, la carga de `EstadoSobre`, la reconciliación fila por fila y la
estrategia para proyecciones administrativas.
