using Finanzas.Application.Common;
using System.Text.Json.Serialization;

namespace Finanzas.Application.Catalogos;

public sealed record TipoGastoVinculado(int IdDescripcionLiquidacion, string Nombre);

public sealed record CuentaContableItem(int IdCuentaContable, int IdUbicacion, string CodigoUbicacion, string NombreUbicacion,
    string TipoDestino, string NumeroCuenta, string DescripcionCuenta, int Estado,
    IReadOnlyList<TipoGastoVinculado> TiposGastoVinculados, int? IdUnidadOrganizacional);

public sealed record CuentaContableCambio(int IdUbicacion, string NumeroCuenta, string DescripcionCuenta,
    int? IdUnidadOrganizacional, IReadOnlyList<int>? IdsDescripcionLiquidacion);

public sealed record CuentaContableFilaImportacion(int NumeroFila, int IdUbicacion, string NumeroCuenta,
    string DescripcionCuenta, int? IdUnidadOrganizacional, IReadOnlyList<int>? IdsDescripcionLiquidacion, bool SincronizarTiposGasto);

public sealed record CuentaContableFilaImportada(int NumeroFila, string Accion, string? Error);

public sealed record CuentaContableImportacion(int Creadas, int Actualizadas, int ConError, IReadOnlyList<CuentaContableFilaImportada> Filas);

public sealed record CuentaContableViatico(int IdCuentaContable, int IdUbicacion, string NumeroCuenta, string DescripcionCuenta)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }
}

public interface ICuentasContables
{
    Task<CatalogoPagina<CuentaContableItem>> ListarAsync(int page, int pageSize, int? idUbicacion, string? search, string? destino, CancellationToken ct);
    Task<CuentaContableItem?> ObtenerAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<CatalogoOpcion>> SeleccionarCuentasAsync(CancellationToken ct);
    Task<IReadOnlyList<CatalogoOpcion>> SeleccionarUbicacionesAsync(string destino, CancellationToken ct);
    Task<IReadOnlyList<CatalogoOpcion>> SeleccionarTiposGastoAsync(string destino, CancellationToken ct);
    Task<IReadOnlyList<CatalogoOpcion>> SeleccionarDepartamentosAsync(CancellationToken ct);
    Task<IReadOnlyList<CuentaContableViatico>> SeleccionarCuentasOficinaAsync(CancellationToken ct);
    Task<IReadOnlyList<CuentaContableViatico>> SeleccionarCuentasBodegaAsync(int idUbicacion, CancellationToken ct);
    Task<CuentaContableItem?> GuardarAsync(int? id, CuentaContableCambio cambio, ContextoOperacion actor, CancellationToken ct);
    Task<CuentaContableItem?> CambiarEstadoAsync(int id, int estado, ContextoOperacion actor, CancellationToken ct);
    Task<CuentaContableImportacion> ImportarAsync(IReadOnlyList<CuentaContableFilaImportacion>? filas, ContextoOperacion actor, CancellationToken ct);
}
