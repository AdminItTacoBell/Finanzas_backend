namespace Finanzas.Application.Liquidaciones;

public sealed record IndicadoresOperativosFinanzas(int Liquidaciones, int CierresCheque, int CargasContables, int Cheques,
    int BodegaCierres, int CajaRevision, int CajaValidacion, int OficinaRevision, int OficinaValidacion, int OficinaReintegros);

public interface IIndicadoresFinanzas
{
    Task<IndicadoresOperativosFinanzas> ConsultarAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<string, int>> PendientesRecordatoriosAsync(CancellationToken ct);
}
