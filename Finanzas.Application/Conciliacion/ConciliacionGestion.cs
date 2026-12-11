using Finanzas.Application.Common;

namespace Finanzas.Application.Conciliacion;

public sealed record ConciliacionCrearRequest(string Proveedor, DateTime FechaInicio, DateTime FechaFin,
    int[] IdsRestaurante, Guid IdentificadorOperacion);
public sealed record ConciliacionRevisionRequest(int IdEstadoRevision, string? Comentario, string VersionRegistro);
public sealed record ConciliacionReprocesoRequest(Guid IdentificadorOperacion);
public sealed record ConciliacionAnularRequest(string Motivo);
public sealed record ConciliacionObservacionRequest(string Observaciones, string? VersionRegistro);
public sealed record ConciliacionObservacionPartida(long Id, string Observaciones, string VersionRegistro);

public sealed class ConciliacionConflictoException(string mensaje, Exception causa) : Exception(mensaje, causa);

public interface IConciliacionGestion
{
    Task<IReadOnlyList<ConciliacionCrudoAnalisisResponse>> AnalizarAsync(IReadOnlyList<ConciliacionCrudoEntrada> archivos,
        AlcanceConciliacion alcance, CancellationToken ct);
    Task<ConciliacionResponse> CrearAsync(ConciliacionCrearRequest entrada, AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
    Task<ConciliacionResponse> RevisarAsync(int id, long resultado, ConciliacionRevisionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
    Task<ConciliacionResponse> ReprocesarAsync(int id, Guid operacion, AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
    Task<ConciliacionResponse> AnularAsync(int id, string motivo, AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
    Task<ConciliacionObservacionTienda> GuardarObservacionTiendaAsync(int id, int restaurante, ConciliacionObservacionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
    Task<ConciliacionObservacionPartida> GuardarObservacionPartidaAsync(int id, long resultado, ConciliacionObservacionRequest entrada,
        AlcanceConciliacion alcance, ContextoOperacion solicitud, CancellationToken ct);
}
