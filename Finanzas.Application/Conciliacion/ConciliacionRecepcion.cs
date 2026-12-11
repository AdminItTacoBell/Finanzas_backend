using Finanzas.Application.Common;

namespace Finanzas.Application.Conciliacion;

public sealed record ConciliacionCargaDirectaResponse(ConciliacionResponse Conciliacion,
    bool HistoricoReutilizado, bool ArchivoReutilizado, string Mensaje);

public sealed record ConciliacionRecepcionResponse(int IdArchivo, bool Reutilizado, string Estado, string Mensaje);

public interface IConciliacionRecepcion
{
    Task<IReadOnlyList<ConciliacionCargaDirectaResponse>> RecibirAsync(IReadOnlyList<ConciliacionCrudoEntrada> archivos,
        DateTime desde, DateTime hasta, AlcanceConciliacion alcance, ContextoOperacion actor, CancellationToken ct);

    Task<ConciliacionRecepcionResponse> RecibirEnBorradorAsync(int id, ConciliacionCrudoEntrada archivo,
        AlcanceConciliacion alcance, ContextoOperacion actor, CancellationToken ct);
}

public interface IConciliacionProcesamiento
{
    Task<bool> ProcesarSiguienteArchivoAsync(CancellationToken ct);
    Task<bool> PrepararSiguienteCorteAsync(CancellationToken ct);
    Task<bool> CruzarSiguienteCorteAsync(CancellationToken ct);
}
