using System.Text.Json.Serialization;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public enum TipoSalidaLote { CajaChica, ViaticosOficina }

public sealed record ConsultaSalidasLote(int Page = 1, int PageSize = 10, string? SearchTerm = null);
public sealed record ArchivoSalidaLote(byte[] Contenido, string NombreArchivo, string TipoContenido);
public sealed record GenerarSalidaLote(IReadOnlyList<int> IdsLiquidacionReintegro, string? Observaciones);
public sealed record AvisoBeneficiarioLote(int IdUsuario, decimal Monto, string NombreUbicacion);
public sealed record FondoCajaRepuesto(int IdCheque, decimal SaldoActual);
public sealed record SalidaLoteGenerada(DetalleSalidaLote Detalle, IReadOnlyList<AvisoBeneficiarioLote> Beneficiarios,
    IReadOnlyList<FondoCajaRepuesto> Fondos);
public sealed class SalidaLoteInvalidaException(string mensaje) : Exception(mensaje);
public sealed record ExportacionLoteOficina(string NumeroLote, string NumeroSemanaLabel,
    IReadOnlyList<LiquidacionExportacionOficina> Liquidaciones, IReadOnlyList<FacturaExportacionOficina> Facturas);

public sealed record LiquidacionExportacionOficina(int IdLiquidacion, decimal MontoIncluido,
    string NombreSolicitante, string? CodigoEmpleado, string? CorreoSolicitante, string? CodigoUbicacion,
    string? NumeroCuenta, int? NumeroSemana);

public sealed record FacturaExportacionOficina(int IdLiquidacion, string? Serie, string? NumeroFactura,
    DateTime? FechaEmision, string? NitEmisor, decimal Monto, decimal? MontoAprobado, string? NumeroCuentaContable,
    int? NumeroSemanaFactura, int? IdDocumentoNoFiscal, string? NumeroDocumento);

public sealed record ExportacionLoteCaja(string NumeroLote, DateTime FechaGeneracion, int NumeroSemana, DateTime SemanaInicio, DateTime SemanaFin,
    IReadOnlyList<LiquidacionExportacionCaja> Liquidaciones, IReadOnlyList<FacturaExportacionCaja> Facturas, IReadOnlyDictionary<int, decimal> ChequesPorUbicacion);

public sealed record LiquidacionExportacionCaja(int IdLiquidacion, decimal MontoIncluido, string NombreSolicitante, string? NombreAprobador,
    int IdUbicacion, string CodigoUbicacion, string NombreUbicacion, string? CorreoUbicacion, string? CodigoEmpleadoUbicacion, string? NumeroCuentaBancaria);

public sealed record FacturaExportacionCaja(int IdLiquidacion, string Concepto, decimal Monto, decimal? MontoAprobado, string? EstadoDetalle,
    string? MotivoRechazo, string? NitEmisor, string? NombreEmisor, string? NumeroFactura, string? Serie, DateTime? FechaEmision,
    int? IdDocumentoNoFiscal, string? NumeroDocumento, string? TipoNombreDocumento, string? NumeroCuentaContable, string? DescripcionCuenta);

public sealed record SalidaLotePendiente(
    int IdLiquidacionReintegro, int IdLiquidacion, string NumeroLiquidacion, string NombreUbicacion,
    string NombreSolicitante, decimal MontoReintegro, int? IdUsuarioCuentaBancaria, string? NombreCuenta,
    string? NumeroCuenta, string? NombreBanco, string EstadoReintegro, string EstadoLiquidacion,
    DateTime FechaCreado, DateTime? FechaAprobacion, DateTime? FechaProgramadaPago)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CodigoUbicacion { get; init; }
}

public sealed record SalidaLoteResumen(
    int IdLiquidacionSalidaLote, string NumeroLote, string TipoSalida, decimal MontoTotal, int CantidadRegistros,
    string EstadoSalida, string? Observaciones, int GeneradoPor, string NombreGeneradoPor, DateTime FechaGeneracion)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ResumenTiendas { get; init; }
}

public sealed record DetalleSalidaLote(
    int IdLiquidacionSalidaLote, string NumeroLote, string TipoSalida, decimal MontoTotal, int CantidadRegistros,
    string EstadoSalida, string? Observaciones, int GeneradoPor, string NombreGeneradoPor, DateTime FechaGeneracion,
    string NombreUbicacion, IReadOnlyList<LiquidacionEnLote> Detalles);

public sealed record LiquidacionEnLote(
    int IdLiquidacionSalidaLoteDetalle, int IdLiquidacion, int? IdLiquidacionReintegro, string NumeroLiquidacion,
    DateTime FechaLiquidacion, string Proveedor, decimal MontoIncluido, string EstadoDetalle,
    string? NombreCuenta, string? NumeroCuenta, string? NombreBanco, DateTime? FechaProgramadaPago);

public interface ISalidasLote
{
    Task<CatalogoPagina<SalidaLotePendiente>> PendientesAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct);
    Task<CatalogoPagina<SalidaLoteResumen>> ListarAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct);
    Task<DetalleSalidaLote?> DetalleAsync(TipoSalidaLote tipo, int idLote, CancellationToken ct);
    Task<ExportacionLoteOficina?> PrepararExportacionOficinaAsync(int idLote, CancellationToken ct);
    Task<ExportacionLoteCaja?> PrepararExportacionCajaAsync(int idLote, CancellationToken ct);
    Task<ExportacionLoteCaja?> PrepararBorradorCajaAsync(DateTime fecha, int usuario, CancellationToken ct);
    Task<SalidaLoteGenerada> GenerarAsync(TipoSalidaLote tipo, GenerarSalidaLote solicitud, ContextoOperacion actor, CancellationToken ct);
    Task<SalidaLoteGenerada?> AprobarCajaAsync(int idLote, ContextoOperacion actor, CancellationToken ct);
}
