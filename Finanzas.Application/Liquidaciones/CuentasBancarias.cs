namespace Finanzas.Application.Liquidaciones;

public sealed record CuentaBancaria(int IdUsuarioCuentaBancaria, int IdBanco, string NombreBanco, string NumeroCuenta,
    string TipoCuenta, string NombreCuenta, string Moneda, bool Estado);

public sealed record DatosCuentaBancaria(int IdBanco, string NumeroCuenta, string TipoCuenta, string NombreCuenta, string Moneda);
public sealed record OpcionCuentaBancaria(int IdUsuarioCuentaBancaria, string NombreCuenta, string NumeroCuenta, string NombreBanco, string Label);
public sealed record OpcionCuenta<T>(T Value, string Label);
public sealed record CatalogosCuentaBancaria(IReadOnlyList<OpcionCuenta<int>> Bancos,
    IReadOnlyList<OpcionCuenta<string>> TiposCuenta, IReadOnlyList<OpcionCuenta<string>> Monedas);

public sealed class CuentaBancariaInvalidaException(string mensaje) : Exception(mensaje);

public interface ICuentasBancarias
{
    Task<CatalogosCuentaBancaria> CatalogosAsync(int? idPais, CancellationToken ct);
    Task<IReadOnlyList<CuentaBancaria>> ListarAsync(int idUsuario, CancellationToken ct);
    Task<IReadOnlyList<OpcionCuentaBancaria>> ParaReintegroAsync(int idLiquidacion, CancellationToken ct);
    Task<CuentaBancaria> CrearAsync(int idUsuario, DatosCuentaBancaria datos, CancellationToken ct);
    Task<CuentaBancaria?> EditarAsync(int idUsuario, int idCuenta, DatosCuentaBancaria datos, CancellationToken ct);
    Task<CuentaBancaria?> CambiarEstadoAsync(int idUsuario, int idCuenta, bool estado, CancellationToken ct);
}
