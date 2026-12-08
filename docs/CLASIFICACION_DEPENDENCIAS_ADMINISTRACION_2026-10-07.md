# Clasificación de dependencias de Finanzas con Administración

Fecha: 2026-10-07  
Origen analizado: `db_bellconnect_gt_dev`  
Base destino: `db_finanzas`

## Resultado ejecutivo

La clasificación se realizó por propiedad definitiva, no solamente por el
esquema actual. Para las 36 tablas que migrarán a Finanzas existen:

| Tipo | Cantidad |
|---|---:|
| FK internas que pueden conservarse | 33 |
| FK externas que deben eliminarse del DDL destino | 45 |
| Entidades externas referenciadas por FK | 11 |
| Procedimientos con referencias SQL externas declaradas | 44 |

Las 45 FK externas no se recrearán en `db_finanzas`. Sus columnas permanecerán
como IDs externos y tendrán índices cuando participen en filtros, uniones o
validaciones.

## Distribución de las 45 FK externas

| Entidad central | FK desde tablas migradas | Tratamiento principal |
|---|---:|---|
| `administracion.Usuario` | 24 | JWT para identidad actual; API por lotes y proyección para nombres/correos. |
| `finanzas.Restaurante` (administrativa) | 6 | ID externo y proyección local de lectura. |
| `administracion.Banco` | 3 | ID externo y proyección local de lectura. |
| `administracion.Ubicacion` | 3 | ID externo, alcance de acceso central y proyección local. |
| `administracion.Departamento` | 2 | ID externo y proyección local. |
| `finanzas.PuntoVenta` (administrativa) | 2 | ID externo y proyección local. |
| `administracion.Destino` | 1 | ID externo y proyección local. |
| `administracion.EstadoFactura` | 1 | ID externo y proyección local. |
| `administracion.Producto` | 1 | ID externo y proyección local para reportes. |
| `administracion.Region` | 1 | ID externo y proyección local. |
| `administracion.TipoPago` | 1 | ID externo y proyección local. |

## Clasificación por mecanismo

### 1. Identidad y autorización

Incluye:

- `Usuario`
- `Rol`
- `Permiso`
- `UsuarioRol`
- `UsuarioPermiso`
- `RolPermiso`
- `UsuarioRestaurante`
- `ModuloAccesoOperativo`

Reglas:

- Finanzas valida localmente la firma, emisor, audiencia y expiración del JWT.
- El ID del usuario autenticado se obtiene del token, nunca del cuerpo enviado
  por el frontend.
- Los permisos financieros deben viajar como claims o resolverse mediante un
  endpoint interno con caché corta.
- El alcance por restaurantes y ubicaciones debe llegar firmado en el token o
  consultarse por una API interna del ERP. No se debe confiar en `localStorage`.
- Si Administración no está disponible y no existe una autorización vigente en
  caché, las operaciones protegidas fallan de forma cerrada; no se concede
  acceso por defecto.
- Los nombres y correos usados en listados, auditorías y notificaciones se
  consultan por lotes o desde una proyección. Nunca se hace una llamada HTTP por
  cada fila.

### 2. Catálogos operativos de uso intensivo

Requieren una proyección local de solo lectura porque intervienen en filtros,
reportes, procedimientos o exportaciones masivas:

- `Usuario` (solo datos mínimos de presentación)
- `Ubicacion`
- `Restaurante`
- `PuntoVenta`
- `Banco`
- `Departamento`
- `Region`
- `Destino`
- `EstadoFactura`
- `Producto`
- `TipoPago`

Estas proyecciones no son tablas maestras. Administración sigue siendo el único
propietario y escritor. Se recomienda ubicarlas en un esquema explícito como
`referencia`, con al menos:

- ID original.
- Código y nombre requeridos por Finanzas.
- Estado activo.
- Versión o `fechaActualizacionOrigen`.
- `fechaSincronizacionUtc`.

La sincronización será mediante API interna por lotes y, posteriormente, por
eventos/outbox si se incorpora ese mecanismo. Debe existir una reconciliación
periódica idempotente. Finanzas nunca consultará directamente el RDS del ERP.

### 3. Validaciones de escritura

Al crear o modificar una transacción financiera:

- Los IDs de banco, ubicación, restaurante, punto de venta y demás catálogos se
  validan contra una proyección vigente o mediante una llamada única al ERP.
- Las validaciones de varios IDs se hacen por lotes.
- Una indisponibilidad del ERP no debe provocar una escritura parcialmente
  validada. La operación se rechaza de forma controlada o se difiere de manera
  explícita.
- No se crea ninguna FK física hacia otro RDS.

### 4. Datos históricos

Los IDs externos se conservan siempre. Para documentos donde el nombre o código
debe permanecer exactamente como estaba al aprobar, cerrar o exportar, Finanzas
guardará también una instantánea del valor relevante. Una proyección actual no
reemplaza un dato histórico legal o contable.

### 5. Calendario fiscal

`CalendarioFiscal`, `CalendarioPeriodo` y `CalendarioSemana` permanecen en
Administración. No se crearán proyecciones para Liquidaciones porque el flujo ya
no utiliza semana operativa.

Todavía existen dos dependencias SQL heredadas a `CalendarioSemana`:

- `finanzas.sp_ViaticosBodega_BuildList`
- `finanzas.sp_ViaticosOficina_CargarDatosExportacion`

También quedan contratos y código heredado con `idCalendarioSemana`. Deben
retirarse o reescribirse para trabajar con fechas antes de migrar esos objetos.

### 6. Estado de sobres

`administracion.EstadoSobre` no es una dependencia externa definitiva. Se
migrará como `finanzas.EstadoSobre`, por lo que la FK desde `finanzas.Sobre` y
las consultas relacionadas serán internas al nuevo RDS.

## Contratos internos requeridos en el ERP

El cliente base `ErpInternalApiClient` ya existe en `Finanzas_Backend`, pero el
ERP todavía no expone contratos internos específicos para Finanzas. Antes de
migrar casos de uso deben implementarse, como mínimo:

1. Consulta masiva de usuarios por IDs con datos mínimos.
2. Consulta del alcance autorizado de restaurantes y ubicaciones por usuario y
   módulo.
3. Consulta masiva o incremental de ubicaciones, restaurantes y puntos de venta.
4. Consulta masiva o incremental de bancos y catálogos geográficos.
5. Consulta masiva o incremental de estados de factura, productos y tipos de
   pago.
6. Marca de versión o fecha de cambio para sincronización idempotente.

Los contratos deben usar la API key interna ya prevista, aceptar lotes, limitar
el tamaño de respuesta, tener timeout corto y devolver errores distinguibles.
No deben exponer entidades EF ni modelos internos del ERP.

## Comportamiento ante fallos

| Caso | Comportamiento |
|---|---|
| Validación JWT | Local; no depende del ERP en cada solicitud. |
| Autorización sin dato vigente | Denegar de forma controlada. |
| Catálogo no disponible | Usar proyección vigente; informar desfase observable. |
| Reporte histórico | Usar IDs, proyecciones y datos instantáneos locales. |
| Sincronización fallida | Reintento limitado, registro y alarma; no detener el API. |
| ERP caído | Finanzas sigue operando donde no se requiera una validación nueva. |

## Decisiones para el baseline

1. Crear las 36 tablas propietarias de Finanzas.
2. Conservar únicamente las 33 FK internas.
3. No crear las 45 FK externas.
4. Indexar las columnas que contienen IDs externos según su patrón de consulta.
5. Cambiar `administracion.EstadoSobre` por `finanzas.EstadoSobre` en FK,
   procedimientos y trigger.
6. Diseñar las proyecciones del esquema `referencia` como objetos separados del
   dominio transaccional y cargarlas antes de habilitar reportes.
7. Eliminar las dependencias de calendario restantes en Liquidaciones.
8. No migrar servicios administrativos de restaurantes, puntos de venta ni
   asignaciones de usuarios al backend financiero.

## Condición para cerrar esta etapa

La clasificación queda aprobada técnicamente con este documento. Antes de
habilitar casos de uso y reportes sobre el nuevo RDS todavía deben definirse las
columnas mínimas de cada proyección y confirmar qué endpoints internos ya
existen o deben construirse.
