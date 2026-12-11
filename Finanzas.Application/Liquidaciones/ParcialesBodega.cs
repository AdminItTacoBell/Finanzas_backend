using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record AlcanceParcialesBodega(int Usuario, bool ConsultaGlobal, bool ExportacionGlobal, bool Operador);
public sealed record ChequeParcialBodega(int IdCheque, string NumeroCheque, string NombreOperador);

public sealed record FacturaParcialBodega(
    int IdLiquidacionDetalle, int NumeroParcial, string NumeroLiquidacion, string? Serie, string NumeroFactura, string Proveedor,
    DateTime FechaFactura, DateTime FechaRegistro, string Concepto, decimal Monto, decimal MontoAprobado,
    string Estado, bool AprobadaFinanzas, bool PendienteRevision);

public sealed record ParcialBodega(
    int NumeroParcial, bool CapturaFinalizada, int CantidadFacturas, decimal MontoRegistrado, decimal AprobadoFinanzas,
    int PendientesRevision, DateTime? FechaFinalizacion, IReadOnlyList<FacturaParcialBodega> Facturas);

public sealed record ParcialesBodega(
    int IdCheque, string NumeroCheque, int ParcialActual, bool PuedeFinalizarCaptura, bool PuedeExportar,
    IReadOnlyList<ParcialBodega> Parciales);

public sealed record FinalizarParcialBodega(int NumeroParcial, Guid IdentificadorOperacion);
public sealed record CapturaParcialBodega(ParcialesBodega Estado, bool Cambiada);

public interface IParcialesBodega
{
    Task<IReadOnlyList<ChequeParcialBodega>> ChequesAsync(AlcanceParcialesBodega alcance, CancellationToken ct);
    Task<ParcialesBodega> ConsultarAsync(int idCheque, AlcanceParcialesBodega alcance, CancellationToken ct);
    Task<CapturaParcialBodega> FinalizarAsync(int idCheque, FinalizarParcialBodega solicitud, AlcanceParcialesBodega alcance,
        ContextoOperacion contexto, CancellationToken ct);
}
