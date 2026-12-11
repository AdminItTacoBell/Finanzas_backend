using Finanzas.Application.Common;

namespace Finanzas.Application.Liquidaciones;

public sealed record ProgramarReintegro(int IdUsuarioCuentaBancaria, DateTime? FechaProgramadaPago, string? Observaciones);
public sealed record PagarReintegro(DateTime? FechaPago, string? ReferenciaPago, string? Observaciones);

public sealed class ReintegroOficinaInvalidoException(string mensaje) : Exception(mensaje);

public interface IReintegrosOficina
{
    Task<ViaticoOficinaReintegro?> ProgramarAsync(int idLiquidacion, ProgramarReintegro datos, ContextoOperacion contexto, CancellationToken ct);
    Task<ViaticoOficinaReintegro?> PagarAsync(int idReintegro, PagarReintegro datos, ContextoOperacion contexto, CancellationToken ct);
}
