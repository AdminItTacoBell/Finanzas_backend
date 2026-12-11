using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public enum AccionOficina { Enviar, FinalizarGerente, RevertirGerente, AprobarFinanzas, RechazarFinanzas, RevertirFinanzas }
public sealed record DecisionViaticoOficina(string? Comentario);
public sealed record RevisionDetalleOficina(string EstadoDetalle, string? MotivoRechazo);
public sealed record AvisoRevisionOficina(int IdUsuarioSolicitante, string NumeroLiquidacion, bool RechazoGerente,
    bool RechazoDetalle = false, string? NumeroFactura = null, string? MotivoRechazo = null);
public sealed record RevisionExpedienteOficina(AvisoRevisionOficina? Aviso);

public interface IRevisionViaticosOficina
{
    Task<RevisionExpedienteOficina?> DecidirAsync(int id, AccionOficina accion, DecisionViaticoOficina? solicitud,
        ContextoOperacion actor, CancellationToken ct);
    Task<RevisionExpedienteOficina?> RevisarDetalleAsync(int id, int idDetalle, RevisionDetalleOficina solicitud,
        ContextoOperacion actor, CancellationToken ct);
}
