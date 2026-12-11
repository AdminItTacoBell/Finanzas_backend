namespace Finanzas.Application.Liquidaciones;

public sealed record DatosExportacionChequeBodega(string NumeroCheque, decimal MontoCheque, DateTime FechaAsignacion,
    bool Cerrado, string CodigoUbicacion, string ElaboradoPor, IReadOnlyList<FacturaReporteChequeBodega> Facturas);

public sealed record FacturaReporteChequeBodega(string? Serie, string NumeroFactura, string NitEmisor, string Proveedor,
    decimal Monto, string Descripcion, string? Referencia, string Liquida, string Region, string Departamento, string? NumeroPlaca,
    decimal? Kilometraje, DateTime FechaEmision, string? EstadoDetalle, string? NumeroCuentaContable,
    int? IdDocumentoNoFiscal, string? NumeroDocumentoNoFiscal);

public interface IExportacionesChequeBodega
{
    Task<DatosExportacionChequeBodega?> LeerExportacionAsync(int idCheque, int idUsuario, bool cargaGp, CancellationToken ct);
}
