using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public enum AccionCaja
{
    Enviar,
    FinalizarGerente,
    RevertirGerente,
    Reenviar,
    AprobarFinanzas,
    RechazarFinanzas,
    RevertirFinanzas
}

public sealed record RevisionDetalleCaja(string EstadoDetalle, string? MotivoRechazo, int? IdCuentaContable);
public sealed record DecisionCajaChica(string? Comentario);
public sealed record CorreccionCajaChica(IReadOnlyList<DetalleCorreccionCaja> Detalles);
public sealed record DetalleCorreccionCaja(int IdLiquidacionDetalle, int IdFacturaSat, string Concepto, string? Descripcion);
public sealed record CajaChicaRevisada(SaldoChequeActualizado? Saldo);

public interface IRevisionCajaChica
{
    Task<bool> DecidirCajaAsync(int id, AccionCaja accion, string? comentario, ContextoOperacion contexto, CancellationToken ct);
    Task<CajaChicaRevisada?> RevisarDetalleCajaAsync(int id, int detalle, RevisionDetalleCaja solicitud,
        bool puedeGerencia, bool puedeFinanzas, ContextoOperacion contexto, CancellationToken ct);
    Task<CajaChicaRevisada?> CorregirCajaAsync(int id, CorreccionCajaChica solicitud, ContextoOperacion contexto, CancellationToken ct);
}
