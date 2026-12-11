using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record RevisionDetalleBodega(string EstadoDetalle, string? MotivoRechazo);
public sealed record DecisionViaticoBodega(string? Comentario);
public sealed record SaldoChequeActualizado(int IdCheque, decimal SaldoActual);
public sealed record DetalleBodegaRevisado(SaldoChequeActualizado? Saldo);

public enum AccionBodega
{
    FinalizarGerente,
    RevertirGerente,
    AprobarFinanzas,
    RechazarFinanzas,
    RevertirFinanzas
}

public interface IRevisionViaticosBodega
{
    Task<DetalleBodegaRevisado?> RevisarDetalleBodegaAsync(int id, int idDetalle, RevisionDetalleBodega solicitud,
        ContextoOperacion contexto, CancellationToken ct);
    Task<bool> DecidirBodegaAsync(int id, AccionBodega accion, string? comentario, ContextoOperacion contexto, CancellationToken ct);
}
