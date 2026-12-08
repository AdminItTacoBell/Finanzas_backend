# Inventario del origen financiero - Desarrollo

Fecha de ejecución: 2026-10-07  
Base origen: `db_bellconnect_gt_dev`  
Base destino: `db_finanzas`  
Script reproducible: `database/migration/00_inventario_finanzas_origen.sql`

## Resultado ejecutivo

El esquema `finanzas` no puede copiarse sin clasificación. Contiene datos
financieros, identidades administrativas duplicadas y relaciones físicas hacia
Administración e Inventario.

| Elemento | Cantidad |
|---|---:|
| Tablas bajo el esquema `finanzas` | 41 |
| Tablas propuestas como propiedad de Finanzas | 36 |
| Tablas propuestas como propiedad de Administración | 6 |
| Filas en tablas financieras | 554,680 |
| Filas en tablas administrativas mal ubicadas | 5,226 |
| Procedimientos almacenados financieros | 47 |
| Triggers financieros | 1 |
| PK | 41 |
| Restricciones UNIQUE | 5 |
| FK declaradas dentro del esquema | 91 |
| FK de Finanzas hacia otros esquemas | 49 |
| FK internas de Finanzas | 42 |
| FK de otros esquemas hacia Finanzas | 9 |
| FK externas según la propiedad definitiva | 45 |
| FK internas entre las 36 tablas definitivas | 33 |
| Índices secundarios | 94 |
| Índices secundarios únicos | 25 |
| CHECK constraints | 34 |
| Secuencias, sinónimos, vistas y funciones | 0 |

No se detectaron referencias directas hacia otro servidor o base de datos en
los módulos SQL inventariados.

## Propiedad propuesta

Estas 36 tablas pertenecen al nuevo microservicio financiero. La lista incluye
`administracion.EstadoSobre`, que actualmente está en otro esquema pero es un
catálogo exclusivo del agregado financiero `Sobre`:

- `AuditoriaFacturasSat`
- `AuditoriaFinanciera`
- `AuditoriaIntegracion`
- `Cheque`
- `CierreCheque`
- `CierreRestaurante`
- `CuentaContable`
- `Deposito`
- `DescripcionLiquidacion`
- `DocumentoNoFiscal`
- `EstadoSobre` (actualmente `administracion.EstadoSobre`)
- `Factura`
- `FacturaDetalle`
- `FacturaInventarioSync`
- `FacturaPago`
- `FacturaSat`
- `FacturaSatDetalle`
- `FacturaSatDetalleImpuesto`
- `IntegracionContableLote`
- `IntegracionContableLoteLinea`
- `LibroVentaDetalle`
- `LibroVentaPeriodo`
- `Liquidacion`
- `LiquidacionAuditoria`
- `LiquidacionDetalle`
- `LiquidacionHistorialEstado`
- `LiquidacionReintegro`
- `LiquidacionSalidaLote`
- `LiquidacionSalidaLoteDetalle`
- `NotaCreditoLibroVenta`
- `Sobre`
- `TipoDocumentoNoFiscal`
- `TipoDocumentoSat`
- `TipoGastoCuentaContable`
- `TipoLiquidacion`
- `UsuarioCuentaBancaria`

Estas seis tablas no deben convertirse en maestras del nuevo RDS financiero:

- `Restaurante`
- `PuntoVenta`
- `UsuarioRestaurante`
- `UsuarioRol`
- `UsuarioPermiso`
- `RolPermiso`

Pertenecen a Administración, identidad o control de accesos. Deben permanecer
en el ERP. Finanzas conservará los identificadores externos necesarios y, para
consultas masivas, podrá utilizar proyecciones locales explícitas.

`finanzas.UsuarioCuentaBancaria` sí pertenece a Finanzas: guarda la cuenta de
pago seleccionada por el usuario, es referenciada por
`finanzas.LiquidacionReintegro` y forma parte de los casos de uso de
Liquidaciones. En el nuevo RDS conservará `idUsuario` e `idBanco` como IDs
externos indexados, sin FK física hacia Administración.

## Frontera central de Administración

Estas 30 tablas quedan bajo propiedad del ERP central y no se migrarán como
maestras al microservicio de Finanzas:

- `administracion.AuditoriaSeguridad`
- `administracion.Banco`
- `administracion.CalendarioFiscal`
- `administracion.CalendarioPeriodo`
- `administracion.CalendarioSemana`
- `administracion.Comunicado`
- `administracion.ContenidoVisual`
- `administracion.CumpleanosComentario`
- `administracion.Departamento`
- `administracion.Destino`
- `administracion.EstadoFactura`
- `administracion.ModuloAccesoOperativo`
- `administracion.Municipio`
- `administracion.Pais`
- `administracion.Permiso`
- `administracion.Producto`
- `administracion.Region`
- `administracion.Rol`
- `administracion.TipoPago`
- `administracion.TipoPuntoVenta`
- `administracion.TipoRestaurante`
- `administracion.TipoUbicacion`
- `administracion.Ubicacion`
- `administracion.Usuario`
- `finanzas.PuntoVenta` (propiedad administrativa; esquema heredado)
- `finanzas.Restaurante` (propiedad administrativa; esquema heredado)
- `finanzas.RolPermiso` (propiedad administrativa; esquema heredado)
- `finanzas.UsuarioPermiso` (propiedad administrativa; esquema heredado)
- `finanzas.UsuarioRestaurante` (propiedad administrativa; esquema heredado)
- `finanzas.UsuarioRol` (propiedad administrativa; esquema heredado)

Los seis objetos con esquema heredado pueden normalizarse posteriormente en
el ERP, pero ese cambio no forma parte del corte inicial: primero se evita
copiarlos al nuevo RDS y se preserva la compatibilidad del sistema existente.

## Volumen relevante

| Tabla | Filas aproximadas |
|---|---:|
| `FacturaDetalle` | 253,142 |
| `Factura` | 63,621 |
| `FacturaPago` | 63,411 |
| `FacturaSatDetalleImpuesto` | 55,406 |
| `FacturaSatDetalle` | 53,616 |
| `AuditoriaIntegracion` | 36,625 |
| `FacturaSat` | 24,890 |
| `CuentaContable` | 1,776 |
| `LiquidacionAuditoria` | 349 |
| `LiquidacionHistorialEstado` | 231 |
| `CierreRestaurante` | 182 |
| `Sobre` | 182 |

El volumen total es manejable para una carga inicial, pero `FacturaDetalle`,
`Factura`, `FacturaPago` y las tablas SAT deben copiarse por lotes y no dentro
de una única transacción extensa.

## Dependencias físicas externas

Actualmente existen 49 FK desde el esquema Finanzas hacia otros esquemas y 42
FK entre objetos del propio esquema. Esas cifras describen la ubicación física,
no la propiedad final. Al considerar únicamente las 36 tablas que migrarán,
quedan 45 FK externas por desacoplar y 33 FK internas por conservar.

Las entidades externas referenciadas por las tablas que sí migrarán son:

- `administracion.Banco`
- `administracion.Departamento`
- `administracion.Destino`
- `administracion.EstadoFactura`
- `administracion.Producto`
- `administracion.Region`
- `administracion.TipoPago`
- `administracion.Ubicacion`
- `administracion.Usuario`
- `finanzas.PuntoVenta` (propiedad administrativa; esquema heredado)
- `finanzas.Restaurante` (propiedad administrativa; esquema heredado)

Estas FK no pueden existir entre RDS separados. En `db_finanzas` se conservarán
las columnas como IDs externos y se crearán índices, pero no FK hacia tablas
administrativas.

## Dependencias desde Inventario y HelpDesk

Inventario tiene nueve FK que apuntan a tablas hoy ubicadas en `finanzas`:

- Ocho dependencias utilizan `finanzas.Restaurante`, que se conservará en el
  ERP como propiedad administrativa.
- `inventario.ConsumoVenta` utiliza `finanzas.FacturaDetalle`. Esta relación
  debe desacoplarse antes de eliminar o volver de solo lectura la tabla antigua.

También existen dos procedimientos `dbo` de HelpDesk que dependen del esquema:

- `dbo.sp_helpdesk_usuarios_bellconnect`
- `dbo.sp_helpdesk_usuarios_directorio`

Ambos dependen de tablas de identidad que permanecerán en el ERP; no deben
redirigirse al RDS financiero.

## Dependencias de procedimientos

De 48 objetos programables —47 procedimientos y un trigger—, 44 consultan
directamente objetos externos. Solamente cuatro no presentan dependencias
externas declaradas:

- `finanzas.GetAuditoriaFinancieraFiltros`
- `finanzas.GetFacturasCatalogo`
- `finanzas.GetLibroVentasPeriodos`
- `finanzas.GetReporteSobreDescuadre`

Entidades administrativas más utilizadas por procedimientos:

| Entidad | Módulos que la consultan |
|---|---:|
| `administracion.Usuario` | 23 |
| `administracion.Ubicacion` | 20 |
| `administracion.Banco` | 14 |
| `administracion.EstadoFactura` | 13 |
| `administracion.TipoPago` | 9 |
| `administracion.EstadoSobre` | 4 |
| `administracion.Producto` | 3 |
| `administracion.Departamento` | 2 |
| `administracion.Region` | 2 |
| `administracion.TipoPuntoVenta` | 2 |
| `administracion.CalendarioSemana` | 2 |
| `administracion.Destino` | 1 |

El trigger `finanzas.trg_CierreRestaurante_GenerarSobre` consulta
`administracion.EstadoSobre`. Al crear el baseline, esa referencia se cambiará
a `finanzas.EstadoSobre`; no requiere una llamada al ERP ni una proyección
administrativa.

## Decisiones derivadas

1. Conservar el esquema `finanzas` en `db_finanzas`; no renombrarlo.
2. Crear las 35 tablas financieras actuales y trasladar también el catálogo
   `administracion.EstadoSobre` como `finanzas.EstadoSobre`.
3. No crear tablas maestras administrativas como parte del baseline.
4. Reemplazar las 45 FK externas por IDs externos indexados.
5. Conservar las 33 FK internas válidas entre las 36 tablas definitivas.
6. Separar los procedimientos en dos grupos:
   - Copiables sin cambios externos.
   - Reescritura necesaria mediante API, datos denormalizados o proyecciones.
7. Resolver `inventario.ConsumoVenta -> finanzas.FacturaDetalle` antes del corte
   definitivo de Facturas.
8. No eliminar todavía tablas ni procedimientos del ERP.

## Próximo paso

Estado al 2026-10-07: el baseline estructural fue generado, probado con rollback
y ejecutado correctamente en `db_finanzas` de Desarrollo. La evidencia se
encuentra en
`docs/EJECUCION_BASELINE_DB_FINANZAS_DEV_2026-10-07.md`.

El baseline ejecutado comprende:

1. Crear el esquema `finanzas`.
2. Crear las 36 tablas financieras sin FK externas.
3. Crear PK, UNIQUE, DEFAULT y CHECK constraints.
4. Crear los índices secundarios que correspondan a las tablas migradas;
   los 94 inventariados incluyen también las seis tablas que permanecerán en
   el ERP.
5. Crear solamente las FK internas válidas.
6. Preparar la migración de datos por orden de dependencias.

Antes de ejecutar el baseline se revisará el DDL generado; este inventario no
ha modificado ninguna tabla ni registro.
