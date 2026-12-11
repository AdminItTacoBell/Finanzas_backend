namespace Finanzas.Application.Liquidaciones;

public sealed record FacturaSatEncontrada(int IdFacturaSat, string? Serie, string NumeroFactura, DateTime FechaEmision,
    string NitEmisor, string NombreEmisor, decimal MontoTotal, string? EstadoSat, bool YaUtilizada);

public interface IFacturaSatBusqueda
{
    Task<IReadOnlyList<FacturaSatEncontrada>> BuscarCajaChicaAsync(string? termino, CancellationToken ct);
    Task<IReadOnlyList<FacturaSatEncontrada>> BuscarOficinaAsync(string? termino, CancellationToken ct);
    Task<IReadOnlyList<FacturaSatEncontrada>> BuscarBodegaAsync(int usuario, int? cheque, string? termino, CancellationToken ct);
}
