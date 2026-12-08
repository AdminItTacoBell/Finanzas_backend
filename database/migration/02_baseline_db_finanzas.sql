/*
    Baseline estructural de db_finanzas.
    Generado desde db_bellconnect_gt_dev mediante Generate-FinanceBaseline.ps1.
    No contiene datos, procedimientos, triggers ni FK hacia AdministraciÃ³n.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'db_finanzas'
    THROW 50000, 'Este baseline solo puede ejecutarse en db_finanzas.', 1;

IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
    THROW 50001, 'db_finanzas debe estar vacÃ­a antes de ejecutar el baseline.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    IF SCHEMA_ID(N'finanzas') IS NULL
        EXEC(N'CREATE SCHEMA [finanzas] AUTHORIZATION [dbo];');

    CREATE TABLE [finanzas].[EstadoSobre]
    (
        [idEstadoSobre] int IDENTITY(1,1) NOT NULL,
        [nombre] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL
    );

    CREATE TABLE [finanzas].[AuditoriaFacturasSat]
    (
        [idAuditoriaFacturaSat] bigint IDENTITY(1,1) NOT NULL,
        [requestId] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaEvento] datetime2(7) NOT NULL,
        [metodoHttp] varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [ruta] varchar(200) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [operacion] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [accion] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [uuid] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [idFacturaSat] int NULL,
        [idTipoDocumentoSat] int NULL,
        [serie] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [numeroFactura] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [origen] varchar(155) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [cantidadDetalles] int NULL,
        [exito] bit NOT NULL,
        [codigoEstadoHttp] smallint NOT NULL,
        [categoriaError] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [codigoError] varchar(80) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [mensaje] nvarchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [duracionMs] int NULL,
        [payloadHash] char(64) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[AuditoriaFinanciera]
    (
        [idAuditoriaFinanciera] bigint IDENTITY(1,1) NOT NULL,
        [modulo] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [entidad] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [idRegistro] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [accion] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [estadoAnteriorJson] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estadoNuevoJson] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [detalleJson] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [descripcion] nvarchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [usuarioAccion] int NULL,
        [fechaAccion] datetime2(7) NOT NULL,
        [ipOrigen] varchar(45) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [correlationId] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[AuditoriaIntegracion]
    (
        [idAuditoriaIntegracion] bigint IDENTITY(1,1) NOT NULL,
        [correlacionId] uniqueidentifier NOT NULL,
        [metodoHttp] varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [ruta] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [operacion] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [tipoEntidad] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [origen] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [exito] bit NOT NULL,
        [codigoEstadoHttp] int NOT NULL,
        [categoriaError] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [codigoError] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [mensaje] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [detalleError] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [payloadEntrada] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [respuestaSalida] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaEvento] datetime NOT NULL,
        [duracionMs] int NULL,
        [noFactura] bigint NULL,
        [serie] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [codigoRestaurante] int NULL,
        [idRestaurante] int NULL,
        [idBanco] int NULL,
        [idDeposito] int NULL,
        [idFactura] bigint NULL,
        [idCierreRestaurante] int NULL,
        [usuarioProceso] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [hostProceso] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL
    );

    CREATE TABLE [finanzas].[Cheque]
    (
        [idCheque] int IDENTITY(1,1) NOT NULL,
        [idUsuarioAsignado] int NOT NULL,
        [numeroCheque] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [montoCheque] decimal(18,2) NOT NULL,
        [saldoActual] decimal(18,2) NOT NULL,
        [fechaAsignacion] date NOT NULL,
        [estado] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [idBanco] int NULL,
        [idUbicacion] int NULL,
        [fechaVencimiento] date NULL,
        [idTipoLiquidacion] int NOT NULL,
        [fechaLimiteRegistro] date NULL
    );

    CREATE TABLE [finanzas].[CierreCheque]
    (
        [idCierreCheque] int IDENTITY(1,1) NOT NULL,
        [idCheque] int NOT NULL,
        [montoGastado] decimal(18,2) NOT NULL,
        [montoSobrante] decimal(18,2) NOT NULL,
        [montoDepositado] decimal(18,2) NOT NULL,
        [fotoComprobante] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaDeposito] date NULL,
        [fechaCierre] datetime2(7) NOT NULL,
        [observaciones] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estado] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaEnvio] datetime2(7) NULL,
        [motivoRechazo] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [comentarioValidacion] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [validadoPor] int NULL,
        [fechaValidacion] datetime2(7) NULL
    );

    CREATE TABLE [finanzas].[CierreRestaurante]
    (
        [idCierreRestaurante] int IDENTITY(1,1) NOT NULL,
        [idRestaurante] int NOT NULL,
        [cantDepo] int NULL,
        [credoCnt] int NULL,
        [credoTot] decimal(17,2) NULL,
        [visanetCnt] int NULL,
        [visanetTot] decimal(17,2) NULL,
        [desctoCnt] int NULL,
        [desctoTot] decimal(17,2) NULL,
        [fecha] date NOT NULL,
        [freeCnt] int NULL,
        [freeTot] decimal(17,2) NULL,
        [grossCnt] int NULL,
        [grossTot] decimal(17,2) NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL
    );

    CREATE TABLE [finanzas].[CuentaContable]
    (
        [idCuentaContable] int IDENTITY(1,1) NOT NULL,
        [idUbicacion] int NOT NULL,
        [numeroCuenta] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcionCuenta] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [estado] bit NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [tipo] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL
    );

    CREATE TABLE [finanzas].[Deposito]
    (
        [idDeposito] int IDENTITY(1,1) NOT NULL,
        [idBanco] int NOT NULL,
        [idRestaurante] int NOT NULL,
        [boleta1] varchar(75) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [boleta2] varchar(75) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [bolsa] varchar(75) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [cajero] int NULL,
        [credomatic] decimal(17,2) NULL,
        [deposito] decimal(17,2) NULL,
        [efectivo] decimal(17,2) NULL,
        [faltante] decimal(17,2) NULL,
        [fecha] datetime NOT NULL,
        [noDepo] int NULL,
        [nombreCajero] varchar(75) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [pago1] decimal(17,2) NULL,
        [pago2] decimal(17,2) NULL,
        [paq] decimal(17,2) NULL,
        [sobrante] decimal(17,2) NULL,
        [venta] varchar(75) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [visanet] decimal(17,2) NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL
    );

    CREATE TABLE [finanzas].[DescripcionLiquidacion]
    (
        [idDescripcionLiquidacion] int IDENTITY(1,1) NOT NULL,
        [idTipoLiquidacion] int NOT NULL,
        [nombre] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(200) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estado] bit NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL
    );

    CREATE TABLE [finanzas].[DocumentoNoFiscal]
    (
        [idDocumentoNoFiscal] int IDENTITY(1,1) NOT NULL,
        [idTipoDocumentoNoFiscal] int NOT NULL,
        [numeroDocumento] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaEmision] date NOT NULL,
        [montoTotal] decimal(18,2) NOT NULL,
        [dpiProveedor] varchar(13) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [nombreLiquida] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [concepto] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estadoInterno] bit NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [idDescripcionLiquidacion] int NULL,
        [idRegion] int NULL,
        [idDepartamento] int NULL,
        [idTipoLiquidacion] int NULL,
        [numeroPlaca] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [kilometraje] decimal(18,2) NULL,
        [noDeposito] nvarchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[Factura]
    (
        [idFactura] bigint IDENTITY(1,1) NOT NULL,
        [noFactura] bigint NOT NULL,
        [serie] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fecha] date NOT NULL,
        [hora] time(7) NULL,
        [bussinesDay] datetime NULL,
        [codigoCajero] int NULL,
        [nombreCajero] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [codigoGerente] int NULL,
        [nombreGerente] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [montoTotal] decimal(17,2) NOT NULL,
        [montoDescuento] decimal(17,2) NOT NULL,
        [cantidadLineas] int NOT NULL,
        [idDestino] int NOT NULL,
        [nit] varchar(15) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [cliente] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [idEstadoFactura] int NOT NULL,
        [idRestaurante] int NOT NULL,
        [idPuntoVenta] int NOT NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL,
        [montoRecibido] decimal(17,2) NOT NULL,
        [montoCambio] decimal(17,2) NOT NULL
    );

    CREATE TABLE [finanzas].[FacturaDetalle]
    (
        [idFacturaDetalle] int IDENTITY(1,1) NOT NULL,
        [idFactura] bigint NOT NULL,
        [idProducto] int NOT NULL,
        [cantidad] int NOT NULL,
        [precio] decimal(17,2) NOT NULL,
        [subtotal] decimal(17,2) NOT NULL,
        [codigoDescuento] int NULL,
        [montoDescuento] decimal(17,2) NOT NULL,
        [estadoLinea] int NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL
    );

    CREATE TABLE [finanzas].[FacturaInventarioSync]
    (
        [idFacturaInventarioSync] bigint IDENTITY(1,1) NOT NULL,
        [idFactura] bigint NOT NULL,
        [idRestaurante] int NOT NULL,
        [noFacturaInventario] nvarchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [estado] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [intentos] int NOT NULL,
        [payload] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [respuestaInventario] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [ultimoError] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaUltimoIntento] datetime NULL,
        [fechaEnviado] datetime NULL,
        [fechaCreado] datetime NOT NULL,
        [fechaModificado] datetime NULL,
        [operacion] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [serie] nvarchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaProximoIntento] datetime NULL,
        [fechaBloqueado] datetime NULL,
        [bloqueadoHasta] datetime NULL,
        [bloqueadoPor] nvarchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [loteProceso] uniqueidentifier NULL,
        [fechaFactura] datetime NULL
    );

    CREATE TABLE [finanzas].[FacturaPago]
    (
        [idFacturaPago] int IDENTITY(1,1) NOT NULL,
        [idFactura] bigint NOT NULL,
        [idTipoPago] int NOT NULL,
        [monto] decimal(17,2) NOT NULL,
        [referencia] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL,
        [autorizacion] varchar(32) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [tarjeta] numeric(4,0) NULL,
        [afiliacion] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [noCourierOrder] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[FacturaSat]
    (
        [idFacturaSat] int IDENTITY(1,1) NOT NULL,
        [idTipoDocumentoSat] int NOT NULL,
        [uuid] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [serie] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [numeroFactura] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaEmision] date NOT NULL,
        [nitEmisor] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombreEmisor] varchar(250) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [montoTotal] decimal(18,2) NOT NULL,
        [estadoSat] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [firmaElectronicaOrigen] nvarchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [firmaElectronica] nvarchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaAnulacion] datetime2(7) NULL,
        [motivoAnulacion] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [creadoEn] datetime2(7) NOT NULL,
        [fechaImportado] datetime2(7) NULL,
        [jsonOriginal] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [origen] varchar(155) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estadoInterno] bit NOT NULL
    );

    CREATE TABLE [finanzas].[FacturaSatDetalle]
    (
        [idFacturaSatDetalle] int IDENTITY(1,1) NOT NULL,
        [idFacturaSat] int NOT NULL,
        [numeroLinea] int NOT NULL,
        [bienOServicio] char(1) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [cantidad] decimal(18,6) NOT NULL,
        [unidadMedida] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [descripcion] varchar(1000) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [precioUnitario] decimal(18,6) NOT NULL,
        [precio] decimal(18,6) NOT NULL,
        [descuento] decimal(18,6) NOT NULL,
        [totalLinea] decimal(18,6) NOT NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [estado] bit NOT NULL
    );

    CREATE TABLE [finanzas].[FacturaSatDetalleImpuesto]
    (
        [idFacturaSatDetalleImpuesto] int IDENTITY(1,1) NOT NULL,
        [idFacturaSatDetalle] int NOT NULL,
        [nombreCorto] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [codigoUnidadGravable] varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [montoGravable] decimal(18,6) NULL,
        [montoImpuesto] decimal(18,6) NOT NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [estado] bit NOT NULL
    );

    CREATE TABLE [finanzas].[IntegracionContableLote]
    (
        [idIntegracionContableLote] int IDENTITY(1,1) NOT NULL,
        [numeroLote] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [origenIntegracion] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaTransaccion] date NOT NULL,
        [referencia] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombreArchivo] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [rutaArchivo] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [totalLineas] int NOT NULL,
        [totalDebito] decimal(17,2) NOT NULL,
        [totalCredito] decimal(17,2) NOT NULL,
        [estadoIntegracion] int NOT NULL,
        [correlationId] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [mensajeResultado] varchar(1000) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [codigoResultado] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [detalleError] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [requestSoap] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [responseSoap] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaEnvio] datetime NULL,
        [fechaRespuesta] datetime NULL,
        [intentosEnvios] int NOT NULL,
        [estado] int NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL
    );

    CREATE TABLE [finanzas].[IntegracionContableLoteLinea]
    (
        [idIntegracionContableLoteLinea] int IDENTITY(1,1) NOT NULL,
        [idIntegracionContableLote] int NOT NULL,
        [ordenLinea] int NOT NULL,
        [numeroCuenta] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [montoDebito] decimal(17,2) NOT NULL,
        [montoCredito] decimal(17,2) NOT NULL,
        [estado] int NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL
    );

    CREATE TABLE [finanzas].[LibroVentaDetalle]
    (
        [idLibroVentaDetalle] bigint IDENTITY(1,1) NOT NULL,
        [idLibroVentaPeriodo] bigint NOT NULL,
        [idPuntoVenta] int NULL,
        [fecha_operacion] date NOT NULL,
        [tipo_documento] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [serie_documento] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [correlativo_desde] int NOT NULL,
        [correlativo_hasta] int NOT NULL,
        [totalDocumentos] int NOT NULL,
        [montoTotal] decimal(17,2) NOT NULL,
        [estado] int NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL
    );

    CREATE TABLE [finanzas].[LibroVentaPeriodo]
    (
        [idLibroVentaPeriodo] bigint IDENTITY(1,1) NOT NULL,
        [idRestaurante] int NOT NULL,
        [folio_inicial] int NOT NULL,
        [folio_final] int NOT NULL,
        [mes] tinyint NOT NULL,
        [anio] smallint NOT NULL,
        [estado_libro] int NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL
    );

    CREATE TABLE [finanzas].[Liquidacion]
    (
        [idLiquidacion] int IDENTITY(1,1) NOT NULL,
        [idTipoLiquidacion] int NOT NULL,
        [idCheque] int NULL,
        [idUbicacion] int NULL,
        [idUsuarioSolicitante] int NOT NULL,
        [idUsuarioAprobador] int NULL,
        [numeroLiquidacion] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [fechaLiquidacion] date NOT NULL,
        [montoTotal] decimal(18,2) NOT NULL,
        [montoAprobado] decimal(18,2) NULL,
        [estadoActual] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [observaciones] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [fechaEnvio] datetime2(7) NULL,
        [fechaAprobacion] datetime2(7) NULL,
        [fechaCierre] datetime2(7) NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL
    );

    CREATE TABLE [finanzas].[LiquidacionAuditoria]
    (
        [idLiquidacionAuditoria] int IDENTITY(1,1) NOT NULL,
        [idLiquidacion] int NULL,
        [tablaAfectada] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [idRegistroAfectado] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [accion] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [estadoActual] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [descripcion] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [usuarioAccion] int NULL,
        [fechaAccion] datetime2(7) NOT NULL,
        [ipOrigen] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [detalleJson] nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[LiquidacionDetalle]
    (
        [idLiquidacionDetalle] int IDENTITY(1,1) NOT NULL,
        [idLiquidacion] int NOT NULL,
        [idDescripcionLiquidacion] int NULL,
        [idFacturaSat] int NULL,
        [fechaGasto] date NOT NULL,
        [concepto] varchar(250) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [monto] decimal(18,2) NOT NULL,
        [montoAprobado] decimal(18,2) NULL,
        [estadoDetalle] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [motivoRechazo] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [nombreLiquidador] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [numeroPlaca] varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [kilometraje] decimal(18,2) NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL,
        [idDepartamento] int NULL,
        [idCuentaContable] int NULL,
        [idReciboNoFiscal] int NULL,
        [idDocumentoNoFiscal] int NULL
    );

    CREATE TABLE [finanzas].[LiquidacionHistorialEstado]
    (
        [idLiquidacionHistorialEstado] int IDENTITY(1,1) NOT NULL,
        [idLiquidacion] int NOT NULL,
        [estado] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [comentario] varchar(300) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [usuarioAccion] int NOT NULL,
        [fechaAccion] datetime2(7) NOT NULL
    );

    CREATE TABLE [finanzas].[LiquidacionReintegro]
    (
        [idLiquidacionReintegro] int IDENTITY(1,1) NOT NULL,
        [idLiquidacion] int NOT NULL,
        [idUsuarioCuentaBancaria] int NULL,
        [montoReintegro] decimal(18,2) NOT NULL,
        [fechaProgramadaPago] date NULL,
        [fechaPago] date NULL,
        [referenciaPago] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estado] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [observaciones] varchar(300) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [idCuentaContable] int NULL
    );

    CREATE TABLE [finanzas].[LiquidacionSalidaLote]
    (
        [idLiquidacionSalidaLote] int IDENTITY(1,1) NOT NULL,
        [tipoSalida] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [numeroLote] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [archivoSalidaUrl] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [montoTotal] decimal(18,2) NOT NULL,
        [cantidadRegistros] int NOT NULL,
        [generadoPor] int NOT NULL,
        [fechaGeneracion] datetime2(7) NOT NULL,
        [estado] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [observaciones] varchar(300) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[LiquidacionSalidaLoteDetalle]
    (
        [idLiquidacionSalidaLoteDetalle] int IDENTITY(1,1) NOT NULL,
        [idLiquidacionSalidaLote] int NOT NULL,
        [idLiquidacion] int NOT NULL,
        [idLiquidacionReintegro] int NULL,
        [montoIncluido] decimal(18,2) NOT NULL,
        [estado] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [observaciones] varchar(300) COLLATE SQL_Latin1_General_CP1_CI_AS NULL
    );

    CREATE TABLE [finanzas].[NotaCreditoLibroVenta]
    (
        [idNotaCreditoLibroVenta] bigint IDENTITY(1,1) NOT NULL,
        [idRestaurante] int NOT NULL,
        [fechaOperacion] date NOT NULL,
        [serieDocumento] varchar(20) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [correlativoDesde] int NOT NULL,
        [correlativoHasta] int NOT NULL,
        [totalDocumentos] int NOT NULL,
        [montoTotal] decimal(17,2) NOT NULL,
        [estado] int NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [documentoReferencia] bigint NOT NULL
    );

    CREATE TABLE [finanzas].[Sobre]
    (
        [idSobre] int IDENTITY(1,1) NOT NULL,
        [idRestaurante] int NOT NULL,
        [fechaOperacion] date NOT NULL,
        [idEstadoSobre] int NOT NULL,
        [validadoPor] int NULL,
        [fechaValidado] datetime NULL,
        [observacionValidacion] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [cerradoPor] int NULL,
        [fechaCerrado] datetime NULL,
        [observacionCierre] varchar(500) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [creadoPor] int NULL,
        [fechaCreado] datetime NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime NULL,
        [estado] int NOT NULL,
        [idCierreRestaurante] int NOT NULL
    );

    CREATE TABLE [finanzas].[TipoDocumentoNoFiscal]
    (
        [idTipoDocumentoNoFiscal] int IDENTITY(1,1) NOT NULL,
        [codigo] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombre] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estado] bit NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL
    );

    CREATE TABLE [finanzas].[TipoDocumentoSat]
    (
        [idTipoDocumentoSat] int IDENTITY(1,1) NOT NULL,
        [codigo] varchar(10) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombre] varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(200) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [estado] bit NOT NULL
    );

    CREATE TABLE [finanzas].[TipoGastoCuentaContable]
    (
        [idDescripcionLiquidacion] int NOT NULL,
        [idCuentaContable] int NOT NULL,
        [idUnidadOrganizacional] int NOT NULL
    );

    CREATE TABLE [finanzas].[TipoLiquidacion]
    (
        [idTipoLiquidacion] int IDENTITY(1,1) NOT NULL,
        [codigo] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombre] varchar(120) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [descripcion] varchar(250) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
        [requiereCheque] bit NOT NULL,
        [requiereReintegro] bit NOT NULL,
        [estado] bit NOT NULL,
        [creadoPor] int NOT NULL,
        [fechaCreado] datetime2(7) NOT NULL,
        [modificadoPor] int NULL,
        [fechaModificado] datetime2(7) NULL
    );

    CREATE TABLE [finanzas].[UsuarioCuentaBancaria]
    (
        [idUsuarioCuentaBancaria] int IDENTITY(1,1) NOT NULL,
        [idUsuario] int NOT NULL,
        [idBanco] int NOT NULL,
        [numeroCuenta] varchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [tipoCuenta] varchar(30) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [nombreCuenta] varchar(150) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [moneda] char(3) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
        [estado] bit NOT NULL
    );

    /* DEFAULT constraints. */
    ALTER TABLE [finanzas].[EstadoSobre] ADD CONSTRAINT [DF_EstadoSobre_estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[EstadoSobre] ADD CONSTRAINT [DF_EstadoSobre_fechaCreado] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[AuditoriaFacturasSat] ADD CONSTRAINT [DF_AuditoriaFacturasSat_fechaEvento] DEFAULT (sysutcdatetime()) FOR [fechaEvento];
    ALTER TABLE [finanzas].[AuditoriaFinanciera] ADD CONSTRAINT [DF_AuditoriaFinanciera_fechaAccion] DEFAULT (sysutcdatetime()) FOR [fechaAccion];
    ALTER TABLE [finanzas].[AuditoriaIntegracion] ADD CONSTRAINT [DF_AuditoriaIntegracion_correlacionId] DEFAULT (newid()) FOR [correlacionId];
    ALTER TABLE [finanzas].[AuditoriaIntegracion] ADD CONSTRAINT [DF_AuditoriaIntegracion_fechaCreado] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[AuditoriaIntegracion] ADD CONSTRAINT [DF_AuditoriaIntegracion_fechaEvento] DEFAULT (getdate()) FOR [fechaEvento];
    ALTER TABLE [finanzas].[Cheque] ADD CONSTRAINT [DF_Cheque_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[CierreRestaurante] ADD CONSTRAINT [DF__CierreRes__estad__2A164134] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[CierreRestaurante] ADD CONSTRAINT [DF__CierreRes__fecha__29221CFB] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[CuentaContable] ADD CONSTRAINT [DF_CajaChicaCuentaContable_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[CuentaContable] ADD CONSTRAINT [DF_CajaChicaCuentaContable_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[CuentaContable] ADD CONSTRAINT [DF_CuentaContable_Tipo] DEFAULT ('CAJA_CHICA') FOR [tipo];
    ALTER TABLE [finanzas].[Deposito] ADD CONSTRAINT [DF__Deposito__estado__245D67DE] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[Deposito] ADD CONSTRAINT [DF__Deposito__fechaC__236943A5] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[DescripcionLiquidacion] ADD CONSTRAINT [DF_DescripcionLiquidacion_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[DescripcionLiquidacion] ADD CONSTRAINT [DF_DescripcionLiquidacion_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[DocumentoNoFiscal] ADD CONSTRAINT [DF_DocumentoNoFiscal_EstadoInterno] DEFAULT ((1)) FOR [estadoInterno];
    ALTER TABLE [finanzas].[DocumentoNoFiscal] ADD CONSTRAINT [DF_DocumentoNoFiscal_FechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [DF__Factura__estado__10566F31] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [DF__Factura__fechaCr__0F624AF8] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [DF__Factura__montoDe__0E6E26BF] DEFAULT ((0)) FOR [montoDescuento];
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [DF_Factura_montoCambio] DEFAULT ((0)) FOR [montoCambio];
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [DF_Factura_montoRecibido] DEFAULT ((0)) FOR [montoRecibido];
    ALTER TABLE [finanzas].[FacturaDetalle] ADD CONSTRAINT [DF__FacturaDe__estad__18EBB532] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[FacturaDetalle] ADD CONSTRAINT [DF__FacturaDe__fecha__17F790F9] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[FacturaDetalle] ADD CONSTRAINT [DF__FacturaDe__monto__17036CC0] DEFAULT ((0)) FOR [montoDescuento];
    ALTER TABLE [finanzas].[FacturaInventarioSync] ADD CONSTRAINT [DF_FacturaInventarioSync_estado] DEFAULT ('PENDIENTE') FOR [estado];
    ALTER TABLE [finanzas].[FacturaInventarioSync] ADD CONSTRAINT [DF_FacturaInventarioSync_fechaCreado] DEFAULT (dateadd(hour,(-6),sysutcdatetime())) FOR [fechaCreado];
    ALTER TABLE [finanzas].[FacturaInventarioSync] ADD CONSTRAINT [DF_FacturaInventarioSync_intentos] DEFAULT ((0)) FOR [intentos];
    ALTER TABLE [finanzas].[FacturaInventarioSync] ADD CONSTRAINT [DF_FacturaInventarioSync_operacion] DEFAULT ('DESCARGA_VENTA') FOR [operacion];
    ALTER TABLE [finanzas].[FacturaPago] ADD CONSTRAINT [DF__FacturaPa__estad__1EA48E88] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[FacturaPago] ADD CONSTRAINT [DF__FacturaPa__fecha__1DB06A4F] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[FacturaSat] ADD CONSTRAINT [DF_FacturaSat_CreadoEn] DEFAULT (sysutcdatetime()) FOR [creadoEn];
    ALTER TABLE [finanzas].[FacturaSat] ADD CONSTRAINT [DF_FacturaSat_EstadoInterno] DEFAULT ((1)) FOR [estadoInterno];
    ALTER TABLE [finanzas].[FacturaSatDetalle] ADD CONSTRAINT [DF_FacturaSatDetalle_Descuento] DEFAULT ((0)) FOR [descuento];
    ALTER TABLE [finanzas].[FacturaSatDetalle] ADD CONSTRAINT [DF_FacturaSatDetalle_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[FacturaSatDetalle] ADD CONSTRAINT [DF_FacturaSatDetalle_FechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] ADD CONSTRAINT [DF_FacturaSatDetalleImpuesto_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] ADD CONSTRAINT [DF_FacturaSatDetalleImpuesto_FechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[IntegracionContableLote] ADD CONSTRAINT [DF_IntegracionContableLote_intentosEnvios] DEFAULT ((0)) FOR [intentosEnvios];
    ALTER TABLE [finanzas].[Liquidacion] ADD CONSTRAINT [DF_Liquidacion_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[Liquidacion] ADD CONSTRAINT [DF_Liquidacion_MontoTotal] DEFAULT ((0)) FOR [montoTotal];
    ALTER TABLE [finanzas].[LiquidacionAuditoria] ADD CONSTRAINT [DF_LiquidacionAuditoria_fechaAccion] DEFAULT (sysutcdatetime()) FOR [fechaAccion];
    ALTER TABLE [finanzas].[LiquidacionDetalle] ADD CONSTRAINT [DF_LiquidacionDetalle_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[LiquidacionHistorialEstado] ADD CONSTRAINT [DF_LiquidacionHistorialEstado_fechaAccion] DEFAULT (sysutcdatetime()) FOR [fechaAccion];
    ALTER TABLE [finanzas].[LiquidacionSalidaLote] ADD CONSTRAINT [DF_LiquidacionSalidaLote_fechaGeneracion] DEFAULT (sysutcdatetime()) FOR [fechaGeneracion];
    ALTER TABLE [finanzas].[Sobre] ADD CONSTRAINT [DF_Sobre_estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[Sobre] ADD CONSTRAINT [DF_Sobre_fechaCreado] DEFAULT (getdate()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[TipoDocumentoNoFiscal] ADD CONSTRAINT [DF_TipoDocumentoNoFiscal_CreadoPor] DEFAULT ((1)) FOR [creadoPor];
    ALTER TABLE [finanzas].[TipoDocumentoNoFiscal] ADD CONSTRAINT [DF_TipoDocumentoNoFiscal_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[TipoDocumentoNoFiscal] ADD CONSTRAINT [DF_TipoDocumentoNoFiscal_FechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[TipoDocumentoSat] ADD CONSTRAINT [DF_TipoDocumentoSat_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[TipoLiquidacion] ADD CONSTRAINT [DF_TipoLiquidacion_Estado] DEFAULT ((1)) FOR [estado];
    ALTER TABLE [finanzas].[TipoLiquidacion] ADD CONSTRAINT [DF_TipoLiquidacion_fechaCreado] DEFAULT (sysutcdatetime()) FOR [fechaCreado];
    ALTER TABLE [finanzas].[TipoLiquidacion] ADD CONSTRAINT [DF_TipoLiquidacion_RequiereCheque] DEFAULT ((0)) FOR [requiereCheque];
    ALTER TABLE [finanzas].[TipoLiquidacion] ADD CONSTRAINT [DF_TipoLiquidacion_RequiereReintegro] DEFAULT ((0)) FOR [requiereReintegro];
    ALTER TABLE [finanzas].[UsuarioCuentaBancaria] ADD CONSTRAINT [DF_UsuarioCuentaBancaria_Estado] DEFAULT ((1)) FOR [estado];

    /* CHECK constraints. */
    ALTER TABLE [finanzas].[Cheque] WITH CHECK ADD CONSTRAINT [CK_Cheque_FechaLimiteRegistro] CHECK ([fechaLimiteRegistro] IS NULL OR [fechaVencimiento] IS NULL OR [fechaLimiteRegistro]>=[fechaVencimiento]);
    ALTER TABLE [finanzas].[Cheque] WITH CHECK ADD CONSTRAINT [CK_Cheque_Montos] CHECK ([montoCheque]>=(0) AND [saldoActual]>=(0));
    ALTER TABLE [finanzas].[CierreCheque] WITH CHECK ADD CONSTRAINT [CK_CierreCheque_Montos] CHECK ([montoGastado]>=(0) AND [montoSobrante]>=(0) AND [montoDepositado]>=(0));
    ALTER TABLE [finanzas].[CuentaContable] WITH CHECK ADD CONSTRAINT [CK_CuentaContable_Tipo] CHECK ([tipo]='BODEGA' OR [tipo]='OFICINA' OR [tipo]='CAJA_CHICA');
    ALTER TABLE [finanzas].[DocumentoNoFiscal] WITH CHECK ADD CONSTRAINT [CK_DocumentoNoFiscal_Monto] CHECK ([montoTotal]>(0) AND [montoTotal]<(150.00));
    ALTER TABLE [finanzas].[FacturaInventarioSync] WITH CHECK ADD CONSTRAINT [CK_FacturaInventarioSync_estado] CHECK ([estado]='ERROR' OR [estado]='ENVIADO' OR [estado]='PROCESANDO' OR [estado]='PENDIENTE');
    ALTER TABLE [finanzas].[FacturaInventarioSync] WITH CHECK ADD CONSTRAINT [CK_FacturaInventarioSync_operacion] CHECK ([operacion]='ANULAR_VENTA' OR [operacion]='DESCARGA_VENTA');
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalle_Cantidad] CHECK ([cantidad]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalle_Descuento] CHECK ([descuento]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalle_Precio] CHECK ([precio]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalle_PrecioUnitario] CHECK ([precioUnitario]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalle_TotalLinea] CHECK ([totalLinea]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalleImpuesto_MontoGravable] CHECK ([montoGravable]>=(0));
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] WITH CHECK ADD CONSTRAINT [CK_FacturaSatDetalleImpuesto_MontoImpuesto] CHECK ([montoImpuesto]>=(0));
    ALTER TABLE [finanzas].[IntegracionContableLote] WITH CHECK ADD CONSTRAINT [CK_IntegracionContableLote_Intentos] CHECK ([intentosEnvios]>=(0));
    ALTER TABLE [finanzas].[IntegracionContableLote] WITH CHECK ADD CONSTRAINT [CK_IntegracionContableLote_Totales] CHECK ([totalDebito]>=(0) AND [totalCredito]>=(0));
    ALTER TABLE [finanzas].[IntegracionContableLote] WITH CHECK ADD CONSTRAINT [CK_IntegracionContableLote_TotalLineas] CHECK ([totalLineas]>=(0));
    ALTER TABLE [finanzas].[IntegracionContableLoteLinea] WITH CHECK ADD CONSTRAINT [CK_IntegracionContableLoteLinea_Montos] CHECK ([montoDebito]>=(0) AND [montoCredito]>=(0));
    ALTER TABLE [finanzas].[IntegracionContableLoteLinea] WITH CHECK ADD CONSTRAINT [CK_IntegracionContableLoteLinea_Orden] CHECK ([ordenLinea]>=(1));
    ALTER TABLE [finanzas].[LibroVentaDetalle] WITH CHECK ADD CONSTRAINT [CK_LibroVentaDetalle_Correlativos] CHECK ([correlativo_hasta]>=[correlativo_desde]);
    ALTER TABLE [finanzas].[LibroVentaDetalle] WITH CHECK ADD CONSTRAINT [CK_LibroVentaDetalle_TipoDocumento] CHECK ([tipo_documento]='NOTA_CREDITO' OR [tipo_documento]='FACTURA');
    ALTER TABLE [finanzas].[LibroVentaDetalle] WITH CHECK ADD CONSTRAINT [CK_LibroVentaDetalle_TotalDocumentos] CHECK ([totalDocumentos]>=(0));
    ALTER TABLE [finanzas].[LibroVentaPeriodo] WITH CHECK ADD CONSTRAINT [CK_LibroVentaPeriodo_Anio] CHECK ([anio]>=(2000) AND [anio]<=(2100));
    ALTER TABLE [finanzas].[LibroVentaPeriodo] WITH CHECK ADD CONSTRAINT [CK_LibroVentaPeriodo_Folios] CHECK ([folio_final]>=[folio_inicial]);
    ALTER TABLE [finanzas].[LibroVentaPeriodo] WITH CHECK ADD CONSTRAINT [CK_LibroVentaPeriodo_Mes] CHECK ([mes]>=(1) AND [mes]<=(12));
    ALTER TABLE [finanzas].[Liquidacion] WITH CHECK ADD CONSTRAINT [CK_Liquidacion_Montos] CHECK ([montoTotal]>=(0) AND ([montoAprobado] IS NULL OR [montoAprobado]>=(0)));
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [CK_LiquidacionDetalle_DocumentoExclusivo] CHECK (NOT ([idFacturaSat] IS NOT NULL AND [idDocumentoNoFiscal] IS NOT NULL));
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [CK_LiquidacionDetalle_Kilometraje] CHECK ([kilometraje] IS NULL OR [kilometraje]>=(0));
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [CK_LiquidacionDetalle_Montos] CHECK ([monto]>=(0) AND ([montoAprobado] IS NULL OR [montoAprobado]>=(0)));
    ALTER TABLE [finanzas].[LiquidacionReintegro] WITH CHECK ADD CONSTRAINT [CK_LiquidacionReintegro_Monto] CHECK ([montoReintegro]>=(0));
    ALTER TABLE [finanzas].[LiquidacionSalidaLote] WITH CHECK ADD CONSTRAINT [CK_LiquidacionSalidaLote_Monto] CHECK ([montoTotal]>=(0) AND [cantidadRegistros]>=(0));
    ALTER TABLE [finanzas].[LiquidacionSalidaLoteDetalle] WITH CHECK ADD CONSTRAINT [CK_LiquidacionSalidaLoteDetalle_Monto] CHECK ([montoIncluido]>=(0));
    ALTER TABLE [finanzas].[NotaCreditoLibroVenta] WITH CHECK ADD CONSTRAINT [CK_NotaCreditoLibroVenta_Correlativos] CHECK ([correlativoHasta]>=[correlativoDesde]);
    ALTER TABLE [finanzas].[NotaCreditoLibroVenta] WITH CHECK ADD CONSTRAINT [CK_NotaCreditoLibroVenta_TotalDocumentos] CHECK ([totalDocumentos]>=(1));

    /* PRIMARY KEY and UNIQUE constraints. */
    ALTER TABLE [finanzas].[EstadoSobre] ADD CONSTRAINT [PK_EstadoSobre] PRIMARY KEY CLUSTERED ([idEstadoSobre] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[AuditoriaFacturasSat] ADD CONSTRAINT [PK_AuditoriaFacturasSat] PRIMARY KEY CLUSTERED ([idAuditoriaFacturaSat] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[AuditoriaFinanciera] ADD CONSTRAINT [PK_AuditoriaFinanciera] PRIMARY KEY CLUSTERED ([idAuditoriaFinanciera] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[AuditoriaIntegracion] ADD CONSTRAINT [PK_AuditoriaIntegracion] PRIMARY KEY CLUSTERED ([idAuditoriaIntegracion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[Cheque] ADD CONSTRAINT [PK_Cheque] PRIMARY KEY CLUSTERED ([idCheque] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[CierreCheque] ADD CONSTRAINT [PK_CierreCheque] PRIMARY KEY CLUSTERED ([idCierreCheque] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[CierreRestaurante] ADD CONSTRAINT [PK_CierreRestaurante] PRIMARY KEY CLUSTERED ([idCierreRestaurante] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[CuentaContable] ADD CONSTRAINT [PK_CajaChicaCuentaContable] PRIMARY KEY CLUSTERED ([idCuentaContable] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[Deposito] ADD CONSTRAINT [PK_Deposito] PRIMARY KEY CLUSTERED ([idDeposito] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[DescripcionLiquidacion] ADD CONSTRAINT [PK_DescripcionLiquidacion] PRIMARY KEY CLUSTERED ([idDescripcionLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[DocumentoNoFiscal] ADD CONSTRAINT [PK_DocumentoNoFiscal] PRIMARY KEY CLUSTERED ([idDocumentoNoFiscal] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[Factura] ADD CONSTRAINT [PK_Factura] PRIMARY KEY CLUSTERED ([idFactura] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaDetalle] ADD CONSTRAINT [PK_FacturaDetalle] PRIMARY KEY CLUSTERED ([idFacturaDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaInventarioSync] ADD CONSTRAINT [PK_FacturaInventarioSync] PRIMARY KEY CLUSTERED ([idFacturaInventarioSync] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaPago] ADD CONSTRAINT [PK_FacturaPago] PRIMARY KEY CLUSTERED ([idFacturaPago] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaSat] ADD CONSTRAINT [PK_FacturaSat] PRIMARY KEY CLUSTERED ([idFacturaSat] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaSatDetalle] ADD CONSTRAINT [PK_FacturaSatDetalle] PRIMARY KEY CLUSTERED ([idFacturaSatDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] ADD CONSTRAINT [PK_FacturaSatDetalleImpuesto] PRIMARY KEY CLUSTERED ([idFacturaSatDetalleImpuesto] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[IntegracionContableLote] ADD CONSTRAINT [PK_IntegracionContableLote] PRIMARY KEY CLUSTERED ([idIntegracionContableLote] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[IntegracionContableLote] ADD CONSTRAINT [UQ_IntegracionContableLote_NumeroLote_Origen] UNIQUE NONCLUSTERED ([numeroLote] ASC, [origenIntegracion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[IntegracionContableLoteLinea] ADD CONSTRAINT [PK_IntegracionContableLoteLinea] PRIMARY KEY CLUSTERED ([idIntegracionContableLoteLinea] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[IntegracionContableLoteLinea] ADD CONSTRAINT [UQ_IntegracionContableLoteLinea_Lote_Orden] UNIQUE NONCLUSTERED ([idIntegracionContableLote] ASC, [ordenLinea] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LibroVentaDetalle] ADD CONSTRAINT [PK_LibroVentaDetalle] PRIMARY KEY CLUSTERED ([idLibroVentaDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LibroVentaDetalle] ADD CONSTRAINT [UQ_LibroVentaDetalle_Periodo_Fecha_Tipo_Serie] UNIQUE NONCLUSTERED ([idLibroVentaPeriodo] ASC, [fecha_operacion] ASC, [tipo_documento] ASC, [serie_documento] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LibroVentaPeriodo] ADD CONSTRAINT [PK_LibroVentaPeriodo] PRIMARY KEY CLUSTERED ([idLibroVentaPeriodo] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LibroVentaPeriodo] ADD CONSTRAINT [UQ_LibroVentaPeriodo_Restaurante_Anio_Mes] UNIQUE NONCLUSTERED ([idRestaurante] ASC, [anio] ASC, [mes] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[Liquidacion] ADD CONSTRAINT [PK_Liquidacion] PRIMARY KEY CLUSTERED ([idLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionAuditoria] ADD CONSTRAINT [PK_LiquidacionAuditoria] PRIMARY KEY CLUSTERED ([idLiquidacionAuditoria] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionDetalle] ADD CONSTRAINT [PK_LiquidacionDetalle] PRIMARY KEY CLUSTERED ([idLiquidacionDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionHistorialEstado] ADD CONSTRAINT [PK_LiquidacionHistorialEstado] PRIMARY KEY CLUSTERED ([idLiquidacionHistorialEstado] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionReintegro] ADD CONSTRAINT [PK_LiquidacionReintegro] PRIMARY KEY CLUSTERED ([idLiquidacionReintegro] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionSalidaLote] ADD CONSTRAINT [PK_LiquidacionSalidaLote] PRIMARY KEY CLUSTERED ([idLiquidacionSalidaLote] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[LiquidacionSalidaLoteDetalle] ADD CONSTRAINT [PK_LiquidacionSalidaLoteDetalle] PRIMARY KEY CLUSTERED ([idLiquidacionSalidaLoteDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[NotaCreditoLibroVenta] ADD CONSTRAINT [PK_NotaCreditoLibroVenta] PRIMARY KEY CLUSTERED ([idNotaCreditoLibroVenta] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[NotaCreditoLibroVenta] ADD CONSTRAINT [UQ_NotaCreditoLibroVenta_Restaurante_Fecha_Serie_Documento] UNIQUE NONCLUSTERED ([idRestaurante] ASC, [fechaOperacion] ASC, [serieDocumento] ASC, [documentoReferencia] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[Sobre] ADD CONSTRAINT [PK_Sobre] PRIMARY KEY CLUSTERED ([idSobre] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[TipoDocumentoNoFiscal] ADD CONSTRAINT [PK_TipoDocumentoNoFiscal] PRIMARY KEY CLUSTERED ([idTipoDocumentoNoFiscal] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[TipoDocumentoSat] ADD CONSTRAINT [PK_TipoDocumentoSat] PRIMARY KEY CLUSTERED ([idTipoDocumentoSat] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[TipoGastoCuentaContable] ADD CONSTRAINT [PK_TipoGastoCuentaContable] PRIMARY KEY CLUSTERED ([idDescripcionLiquidacion] ASC, [idUnidadOrganizacional] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[TipoLiquidacion] ADD CONSTRAINT [PK_TipoLiquidacion] PRIMARY KEY CLUSTERED ([idTipoLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    ALTER TABLE [finanzas].[UsuarioCuentaBancaria] ADD CONSTRAINT [PK_UsuarioCuentaBancaria] PRIMARY KEY CLUSTERED ([idUsuarioCuentaBancaria] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);

    /* Secondary indexes. */
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFacturasSat_uuid_fecha] ON [finanzas].[AuditoriaFacturasSat] ([uuid] ASC, [fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFacturasSat_exito_fecha] ON [finanzas].[AuditoriaFacturasSat] ([exito] ASC, [fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFacturasSat_requestId] ON [finanzas].[AuditoriaFacturasSat] ([requestId] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFinanciera_EntidadRegistroFecha] ON [finanzas].[AuditoriaFinanciera] ([modulo] ASC, [entidad] ASC, [idRegistro] ASC, [fechaAccion] DESC) INCLUDE ([accion], [usuarioAccion], [descripcion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFinanciera_UsuarioFecha] ON [finanzas].[AuditoriaFinanciera] ([usuarioAccion] ASC, [fechaAccion] DESC) INCLUDE ([modulo], [entidad], [idRegistro], [accion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaFinanciera_Fecha] ON [finanzas].[AuditoriaFinanciera] ([fechaAccion] DESC) INCLUDE ([modulo], [entidad], [idRegistro], [accion], [usuarioAccion], [descripcion], [correlationId]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaIntegracion_fechaEvento] ON [finanzas].[AuditoriaIntegracion] ([fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaIntegracion_operacion_exito] ON [finanzas].[AuditoriaIntegracion] ([operacion] ASC, [exito] ASC, [fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaIntegracion_factura] ON [finanzas].[AuditoriaIntegracion] ([codigoRestaurante] ASC, [serie] ASC, [noFactura] ASC, [fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_AuditoriaIntegracion_ids] ON [finanzas].[AuditoriaIntegracion] ([idFactura] ASC, [idDeposito] ASC, [idCierreRestaurante] ASC, [fechaEvento] DESC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Cheque_NumeroCheque] ON [finanzas].[Cheque] ([numeroCheque] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_CierreCheque_Cheque] ON [finanzas].[CierreCheque] ([idCheque] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_CierreRestaurante_IdRestaurante_Fecha] ON [finanzas].[CierreRestaurante] ([idRestaurante] ASC, [fecha] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_CierreRestaurante_IdRestaurante] ON [finanzas].[CierreRestaurante] ([idRestaurante] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_CierreRestaurante_Fecha] ON [finanzas].[CierreRestaurante] ([fecha] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_CierreRestaurante_Fecha_Estado] ON [finanzas].[CierreRestaurante] ([fecha] ASC, [estado] ASC) INCLUDE ([idCierreRestaurante], [idRestaurante], [grossCnt], [grossTot], [freeTot], [desctoTot], [visanetCnt], [visanetTot], [credoCnt], [credoTot]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_CierreRestaurante_Restaurante_Fecha] ON [finanzas].[CierreRestaurante] ([idRestaurante] ASC, [fecha] ASC) INCLUDE ([idCierreRestaurante]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_CuentaContable_Ubicacion_Cuenta] ON [finanzas].[CuentaContable] ([idUbicacion] ASC, [numeroCuenta] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Deposito_IdBanco] ON [finanzas].[Deposito] ([idBanco] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Deposito_IdRestaurante] ON [finanzas].[Deposito] ([idRestaurante] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Deposito_Fecha] ON [finanzas].[Deposito] ([fecha] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Deposito_Activo_Restaurante_Fecha] ON [finanzas].[Deposito] ([idRestaurante] ASC, [fecha] ASC) INCLUDE ([idDeposito], [cajero], [deposito], [efectivo], [credomatic], [visanet], [sobrante], [faltante], [noDepo], [boleta1], [boleta2], [bolsa], [nombreCajero]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_DescripcionLiquidacion_Tipo_Nombre] ON [finanzas].[DescripcionLiquidacion] ([idTipoLiquidacion] ASC, [nombre] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_DocumentoNoFiscal_NumeroDocumento_FechaEmision] ON [finanzas].[DocumentoNoFiscal] ([numeroDocumento] ASC, [fechaEmision] DESC) INCLUDE ([montoTotal], [dpiProveedor], [nombreLiquida], [concepto], [estadoInterno], [idTipoDocumentoNoFiscal]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Factura_NoFactura_Serie_IdRestaurante] ON [finanzas].[Factura] ([noFactura] ASC, [serie] ASC, [idRestaurante] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_Fecha] ON [finanzas].[Factura] ([fecha] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_IdDestino] ON [finanzas].[Factura] ([idDestino] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_IdEstadoFactura] ON [finanzas].[Factura] ([idEstadoFactura] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_IdRestaurante] ON [finanzas].[Factura] ([idRestaurante] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_IdPuntoVenta] ON [finanzas].[Factura] ([idPuntoVenta] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_BussinesDay_EstadoFactura] ON [finanzas].[Factura] ([bussinesDay] ASC, [idEstadoFactura] ASC, [estado] ASC) INCLUDE ([idFactura], [idRestaurante], [montoTotal], [montoDescuento], [idDestino], [idPuntoVenta], [codigoCajero], [nombreCajero], [noFactura]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_Activa_Restaurante_BusinessDay] ON [finanzas].[Factura] ([idRestaurante] ASC, [bussinesDay] ASC, [idEstadoFactura] ASC) INCLUDE ([idFactura], [idPuntoVenta], [idDestino], [codigoCajero], [montoTotal], [montoDescuento], [noFactura], [nombreCajero]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_Activa_BusinessDay] ON [finanzas].[Factura] ([bussinesDay] ASC, [idRestaurante] ASC, [idEstadoFactura] ASC) INCLUDE ([idFactura], [idPuntoVenta], [idDestino], [codigoCajero], [montoTotal], [montoDescuento], [noFactura], [nombreCajero]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Factura_Fecha_Restaurante_PuntoVenta] ON [finanzas].[Factura] ([fecha] ASC, [idRestaurante] ASC, [idPuntoVenta] ASC) INCLUDE ([idFactura], [noFactura], [serie], [hora], [bussinesDay], [codigoCajero], [nombreCajero], [codigoGerente], [nombreGerente], [montoTotal], [montoDescuento], [cantidadLineas], [idDestino], [nit], [cliente], [idEstadoFactura], [estado]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaDetalle_IdFactura] ON [finanzas].[FacturaDetalle] ([idFactura] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaDetalle_IdProducto] ON [finanzas].[FacturaDetalle] ([idProducto] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaDetalle_IdFactura_Filters] ON [finanzas].[FacturaDetalle] ([idFactura] ASC, [estado] ASC, [estadoLinea] ASC, [codigoDescuento] ASC) INCLUDE ([montoDescuento], [cantidad], [subtotal], [idProducto]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaDetalle_Activo_Factura] ON [finanzas].[FacturaDetalle] ([idFactura] ASC, [codigoDescuento] ASC, [estadoLinea] ASC) INCLUDE ([idProducto], [cantidad], [subtotal], [montoDescuento]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_FacturaInventarioSync_idFactura_operacion] ON [finanzas].[FacturaInventarioSync] ([idFactura] ASC, [operacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaInventarioSync_Proceso] ON [finanzas].[FacturaInventarioSync] ([estado] ASC, [fechaProximoIntento] ASC, [idRestaurante] ASC, [idFacturaInventarioSync] ASC) INCLUDE ([operacion], [intentos], [bloqueadoHasta]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaInventarioSync_estado] ON [finanzas].[FacturaInventarioSync] ([estado] ASC, [fechaCreado] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaInventarioSync_RestauranteFactura] ON [finanzas].[FacturaInventarioSync] ([idRestaurante] ASC, [fechaFactura] ASC, [serie] ASC, [noFacturaInventario] ASC, [operacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaPago_IdFactura] ON [finanzas].[FacturaPago] ([idFactura] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaPago_IdTipoPago] ON [finanzas].[FacturaPago] ([idTipoPago] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaPago_IdFactura_Estado] ON [finanzas].[FacturaPago] ([idFactura] ASC, [estado] ASC) INCLUDE ([idTipoPago], [monto], [afiliacion], [tarjeta], [referencia], [autorizacion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaPago_Activo_Factura] ON [finanzas].[FacturaPago] ([idFactura] ASC, [idTipoPago] ASC) INCLUDE ([monto], [afiliacion], [autorizacion], [referencia], [tarjeta]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaSat_UUID] ON [finanzas].[FacturaSat] ([uuid] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_FacturaSat_UUID] ON [finanzas].[FacturaSat] ([uuid] ASC) WHERE ([uuid] IS NOT NULL) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaSatDetalle_IdFacturaSat] ON [finanzas].[FacturaSatDetalle] ([idFacturaSat] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_FacturaSatDetalle_Factura_Linea] ON [finanzas].[FacturaSatDetalle] ([idFacturaSat] ASC, [numeroLinea] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaSatDetalleImpuesto_IdDetalle] ON [finanzas].[FacturaSatDetalleImpuesto] ([idFacturaSatDetalle] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_FacturaSatDetalleImpuesto_NombreCorto] ON [finanzas].[FacturaSatDetalleImpuesto] ([nombreCorto] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_IntegracionContableLote_FechaCreado] ON [finanzas].[IntegracionContableLote] ([fechaCreado] DESC, [idIntegracionContableLote] DESC) INCLUDE ([fechaTransaccion], [estadoIntegracion], [numeroLote], [origenIntegracion], [referencia], [nombreArchivo], [totalLineas], [totalDebito], [totalCredito], [fechaEnvio], [fechaRespuesta], [intentosEnvios], [codigoResultado], [mensajeResultado]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Liquidacion_NumeroLiquidacion] ON [finanzas].[Liquidacion] ([numeroLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Liquidacion_Tipo_Estado_Fecha] ON [finanzas].[Liquidacion] ([idTipoLiquidacion] ASC, [estadoActual] ASC, [fechaLiquidacion] DESC) INCLUDE ([idLiquidacion], [idUbicacion], [idUsuarioSolicitante], [idUsuarioAprobador], [idCheque], [montoTotal], [montoAprobado], [fechaCreado]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionAuditoria_Liquidacion_Fecha] ON [finanzas].[LiquidacionAuditoria] ([idLiquidacion] ASC, [fechaAccion] DESC) INCLUDE ([tablaAfectada], [idRegistroAfectado], [accion], [usuarioAccion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionAuditoria_Tabla_Registro_Fecha] ON [finanzas].[LiquidacionAuditoria] ([tablaAfectada] ASC, [idRegistroAfectado] ASC, [fechaAccion] DESC) INCLUDE ([idLiquidacion], [accion], [usuarioAccion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionAuditoria_Usuario_Fecha] ON [finanzas].[LiquidacionAuditoria] ([usuarioAccion] ASC, [fechaAccion] DESC) INCLUDE ([idLiquidacion], [tablaAfectada], [idRegistroAfectado], [accion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionAuditoria_Fecha] ON [finanzas].[LiquidacionAuditoria] ([fechaAccion] DESC) INCLUDE ([idLiquidacion], [tablaAfectada], [idRegistroAfectado], [accion], [usuarioAccion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionDetalle_idDocumentoNoFiscal] ON [finanzas].[LiquidacionDetalle] ([idDocumentoNoFiscal] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionDetalle_Liquidacion_Fecha] ON [finanzas].[LiquidacionDetalle] ([idLiquidacion] ASC, [fechaGasto] ASC, [idLiquidacionDetalle] ASC) INCLUDE ([idDescripcionLiquidacion], [idCuentaContable], [idFacturaSat], [idDocumentoNoFiscal], [monto], [montoAprobado], [estadoDetalle]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionHistorialEstado_Liquidacion_Fecha] ON [finanzas].[LiquidacionHistorialEstado] ([idLiquidacion] ASC, [fechaAccion] DESC, [idLiquidacionHistorialEstado] DESC) INCLUDE ([estado], [comentario], [usuarioAccion]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_LiquidacionReintegro_Liquidacion] ON [finanzas].[LiquidacionReintegro] ([idLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_LiquidacionSalidaLote_NumeroLote] ON [finanzas].[LiquidacionSalidaLote] ([numeroLote] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_LiquidacionSalidaLoteDetalle_Lote] ON [finanzas].[LiquidacionSalidaLoteDetalle] ([idLiquidacionSalidaLote] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_NotaCreditoLibroVenta_Restaurante_Fecha] ON [finanzas].[NotaCreditoLibroVenta] ([idRestaurante] ASC, [fechaOperacion] DESC, [idNotaCreditoLibroVenta] DESC) INCLUDE ([serieDocumento], [documentoReferencia], [montoTotal], [totalDocumentos], [estado]) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Sobre_Restaurante_Fecha] ON [finanzas].[Sobre] ([idRestaurante] ASC, [fechaOperacion] ASC) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_Sobre_IdCierreRestaurante] ON [finanzas].[Sobre] ([idCierreRestaurante] ASC) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_Sobre_Activo_Restaurante_Fecha] ON [finanzas].[Sobre] ([idRestaurante] ASC, [fechaOperacion] ASC, [idSobre] DESC) INCLUDE ([idCierreRestaurante], [idEstadoSobre], [validadoPor], [fechaValidado], [cerradoPor], [fechaCerrado]) WHERE ([estado]=(1)) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_TipoDocumentoNoFiscal_Codigo] ON [finanzas].[TipoDocumentoNoFiscal] ([codigo] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_TipoDocumentoSat_Codigo] ON [finanzas].[TipoDocumentoSat] ([codigo] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE NONCLUSTERED INDEX [IX_TipoGastoCuentaContable_Cuenta] ON [finanzas].[TipoGastoCuentaContable] ([idCuentaContable] ASC, [idUnidadOrganizacional] ASC, [idDescripcionLiquidacion] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_TipoLiquidacion_Codigo] ON [finanzas].[TipoLiquidacion] ([codigo] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);
    CREATE UNIQUE NONCLUSTERED INDEX [UX_UsuarioCuentaBancaria_Usuario_Cuenta] ON [finanzas].[UsuarioCuentaBancaria] ([idUsuario] ASC, [numeroCuenta] ASC) WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON);

    /* Internal foreign keys only. */
    ALTER TABLE [finanzas].[LibroVentaDetalle] WITH CHECK ADD CONSTRAINT [FK_LibroVentaDetalle_LibroVentaPeriodo] FOREIGN KEY ([idLibroVentaPeriodo]) REFERENCES [finanzas].[LibroVentaPeriodo] ([idLibroVentaPeriodo]);
    ALTER TABLE [finanzas].[TipoGastoCuentaContable] WITH CHECK ADD CONSTRAINT [FK_TipoGastoCuentaContable_Descripcion] FOREIGN KEY ([idDescripcionLiquidacion]) REFERENCES [finanzas].[DescripcionLiquidacion] ([idDescripcionLiquidacion]);
    ALTER TABLE [finanzas].[TipoGastoCuentaContable] WITH CHECK ADD CONSTRAINT [FK_TipoGastoCuentaContable_CuentaContable] FOREIGN KEY ([idCuentaContable]) REFERENCES [finanzas].[CuentaContable] ([idCuentaContable]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_CuentaContable] FOREIGN KEY ([idCuentaContable]) REFERENCES [finanzas].[CuentaContable] ([idCuentaContable]);
    ALTER TABLE [finanzas].[LiquidacionReintegro] WITH CHECK ADD CONSTRAINT [FK_LiquidacionReintegro_CuentaContable] FOREIGN KEY ([idCuentaContable]) REFERENCES [finanzas].[CuentaContable] ([idCuentaContable]);
    ALTER TABLE [finanzas].[DescripcionLiquidacion] WITH CHECK ADD CONSTRAINT [FK_DescripcionLiquidacion_TipoLiquidacion] FOREIGN KEY ([idTipoLiquidacion]) REFERENCES [finanzas].[TipoLiquidacion] ([idTipoLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionReintegro] WITH CHECK ADD CONSTRAINT [FK_LiquidacionReintegro_CajaChicaCuentaContable] FOREIGN KEY ([idCuentaContable]) REFERENCES [finanzas].[CuentaContable] ([idCuentaContable]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_CajaChicaCuentaContable] FOREIGN KEY ([idCuentaContable]) REFERENCES [finanzas].[CuentaContable] ([idCuentaContable]);
    ALTER TABLE [finanzas].[LiquidacionReintegro] WITH CHECK ADD CONSTRAINT [FK_LiquidacionReintegro_UsuarioCuentaBancaria] FOREIGN KEY ([idUsuarioCuentaBancaria]) REFERENCES [finanzas].[UsuarioCuentaBancaria] ([idUsuarioCuentaBancaria]);
    ALTER TABLE [finanzas].[FacturaDetalle] WITH CHECK ADD CONSTRAINT [FK_FacturaDetalle_Factura] FOREIGN KEY ([idFactura]) REFERENCES [finanzas].[Factura] ([idFactura]);
    ALTER TABLE [finanzas].[Cheque] WITH CHECK ADD CONSTRAINT [FK_Cheque_TipoLiquidacion] FOREIGN KEY ([idTipoLiquidacion]) REFERENCES [finanzas].[TipoLiquidacion] ([idTipoLiquidacion]);
    ALTER TABLE [finanzas].[FacturaSat] WITH CHECK ADD CONSTRAINT [FK_FacturaSat_TipoDocumentoSat] FOREIGN KEY ([idTipoDocumentoSat]) REFERENCES [finanzas].[TipoDocumentoSat] ([idTipoDocumentoSat]);
    ALTER TABLE [finanzas].[IntegracionContableLoteLinea] WITH CHECK ADD CONSTRAINT [FK_IntegracionContableLoteLinea_Lote] FOREIGN KEY ([idIntegracionContableLote]) REFERENCES [finanzas].[IntegracionContableLote] ([idIntegracionContableLote]);
    ALTER TABLE [finanzas].[FacturaPago] WITH CHECK ADD CONSTRAINT [FK_FacturaPago_Factura] FOREIGN KEY ([idFactura]) REFERENCES [finanzas].[Factura] ([idFactura]);
    ALTER TABLE [finanzas].[Liquidacion] WITH CHECK ADD CONSTRAINT [FK_Liquidacion_TipoLiquidacion] FOREIGN KEY ([idTipoLiquidacion]) REFERENCES [finanzas].[TipoLiquidacion] ([idTipoLiquidacion]);
    ALTER TABLE [finanzas].[Liquidacion] WITH CHECK ADD CONSTRAINT [FK_Liquidacion_Cheque] FOREIGN KEY ([idCheque]) REFERENCES [finanzas].[Cheque] ([idCheque]);
    ALTER TABLE [finanzas].[FacturaSatDetalle] WITH CHECK ADD CONSTRAINT [FK_FacturaSatDetalle_FacturaSat] FOREIGN KEY ([idFacturaSat]) REFERENCES [finanzas].[FacturaSat] ([idFacturaSat]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_Liquidacion] FOREIGN KEY ([idLiquidacion]) REFERENCES [finanzas].[Liquidacion] ([idLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_DescripcionLiquidacion] FOREIGN KEY ([idDescripcionLiquidacion]) REFERENCES [finanzas].[DescripcionLiquidacion] ([idDescripcionLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_FacturaSat] FOREIGN KEY ([idFacturaSat]) REFERENCES [finanzas].[FacturaSat] ([idFacturaSat]);
    ALTER TABLE [finanzas].[FacturaSatDetalleImpuesto] WITH CHECK ADD CONSTRAINT [FK_FacturaSatDetalleImpuesto_FacturaSatDetalle] FOREIGN KEY ([idFacturaSatDetalle]) REFERENCES [finanzas].[FacturaSatDetalle] ([idFacturaSatDetalle]);
    ALTER TABLE [finanzas].[LiquidacionHistorialEstado] WITH CHECK ADD CONSTRAINT [FK_LiquidacionHistorialEstado_Liquidacion] FOREIGN KEY ([idLiquidacion]) REFERENCES [finanzas].[Liquidacion] ([idLiquidacion]);
    ALTER TABLE [finanzas].[CierreCheque] WITH CHECK ADD CONSTRAINT [FK_CierreCheque_Cheque] FOREIGN KEY ([idCheque]) REFERENCES [finanzas].[Cheque] ([idCheque]);
    ALTER TABLE [finanzas].[LiquidacionReintegro] WITH CHECK ADD CONSTRAINT [FK_LiquidacionReintegro_Liquidacion] FOREIGN KEY ([idLiquidacion]) REFERENCES [finanzas].[Liquidacion] ([idLiquidacion]);
    ALTER TABLE [finanzas].[DocumentoNoFiscal] WITH CHECK ADD CONSTRAINT [FK_DocumentoNoFiscal_TipoDocumentoNoFiscal] FOREIGN KEY ([idTipoDocumentoNoFiscal]) REFERENCES [finanzas].[TipoDocumentoNoFiscal] ([idTipoDocumentoNoFiscal]);
    ALTER TABLE [finanzas].[LiquidacionDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionDetalle_DocumentoNoFiscal] FOREIGN KEY ([idDocumentoNoFiscal]) REFERENCES [finanzas].[DocumentoNoFiscal] ([idDocumentoNoFiscal]);
    ALTER TABLE [finanzas].[DocumentoNoFiscal] WITH CHECK ADD CONSTRAINT [FK_DocumentoNoFiscal_DescripcionLiquidacion] FOREIGN KEY ([idDescripcionLiquidacion]) REFERENCES [finanzas].[DescripcionLiquidacion] ([idDescripcionLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionSalidaLoteDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionSalidaLoteDetalle_Lote] FOREIGN KEY ([idLiquidacionSalidaLote]) REFERENCES [finanzas].[LiquidacionSalidaLote] ([idLiquidacionSalidaLote]);
    ALTER TABLE [finanzas].[DocumentoNoFiscal] WITH CHECK ADD CONSTRAINT [FK_DocumentoNoFiscal_TipoLiquidacion] FOREIGN KEY ([idTipoLiquidacion]) REFERENCES [finanzas].[TipoLiquidacion] ([idTipoLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionSalidaLoteDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionSalidaLoteDetalle_Liquidacion] FOREIGN KEY ([idLiquidacion]) REFERENCES [finanzas].[Liquidacion] ([idLiquidacion]);
    ALTER TABLE [finanzas].[LiquidacionSalidaLoteDetalle] WITH CHECK ADD CONSTRAINT [FK_LiquidacionSalidaLoteDetalle_Reintegro] FOREIGN KEY ([idLiquidacionReintegro]) REFERENCES [finanzas].[LiquidacionReintegro] ([idLiquidacionReintegro]);
    ALTER TABLE [finanzas].[Sobre] WITH CHECK ADD CONSTRAINT [FK_Sobre_EstadoSobre] FOREIGN KEY ([idEstadoSobre]) REFERENCES [finanzas].[EstadoSobre] ([idEstadoSobre]);
    ALTER TABLE [finanzas].[Sobre] WITH CHECK ADD CONSTRAINT [FK_Sobre_CierreRestaurante] FOREIGN KEY ([idCierreRestaurante]) REFERENCES [finanzas].[CierreRestaurante] ([idCierreRestaurante]);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

