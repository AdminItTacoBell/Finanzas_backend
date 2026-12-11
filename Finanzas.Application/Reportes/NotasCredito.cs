using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;

namespace Finanzas.Application.Reportes;

public sealed record NotaCredito(long IdNotaCreditoLibroVenta, int IdRestaurante, int CodigoRestaurante, string NombreRestaurante,
    DateTime FechaOperacion, string SerieDocumento, long Documento, decimal MontoTotal, int Estado);

public sealed record NotaCreditoCambio(int IdRestaurante, DateTime FechaOperacion, long Documento, decimal MontoTotal, int Estado);
public sealed record NotaCreditoConsulta(int Page, int PageSize, int[] IdsRestaurante, DateTime? FechaInicio, DateTime? FechaFin,
    string? SearchTerm, int? IdPais);

public interface INotasCredito
{
    Task<CatalogoPagina<NotaCredito>> ListarAsync(NotaCreditoConsulta consulta, CancellationToken ct);
    Task<NotaCredito?> ObtenerAsync(long id, CancellationToken ct);
    Task<NotaCredito?> GuardarAsync(long? id, NotaCreditoCambio cambio, ContextoOperacion actor, CancellationToken ct);
    Task<NotaCredito?> CambiarEstadoAsync(long id, int estado, ContextoOperacion actor, CancellationToken ct);
}
