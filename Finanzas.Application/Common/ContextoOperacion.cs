namespace Finanzas.Application.Common;

public sealed record ContextoOperacion(int? UsuarioId, string? IpOrigen, string? CorrelationId);
