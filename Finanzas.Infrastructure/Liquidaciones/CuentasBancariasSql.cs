using System.Data.Common;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class CuentasBancariasSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp) : ICuentasBancarias
{
    private static readonly string[] TiposCuenta = ["AHORRO", "MONETARIA"];
    private static readonly string[] Monedas = ["GTQ", "USD"];

    public async Task<CatalogosCuentaBancaria> CatalogosAsync(int? idPais, CancellationToken ct)
    {
        var bancos = await BancosAsync(ct);
        return new(bancos.Values.Where(x => x.Estado == 1 && (!idPais.HasValue || x.IdPais == idPais))
                .OrderBy(x => x.Nombre).Select(x => new OpcionCuenta<int>(x.IdBanco, x.Nombre)).ToArray(),
            TiposCuenta.Select(x => new OpcionCuenta<string>(x, x)).ToArray(),
            Monedas.Select(x => new OpcionCuenta<string>(x, x)).ToArray());
    }

    public async Task<IReadOnlyList<CuentaBancaria>> ListarAsync(int idUsuario, CancellationToken ct)
    {
        var cuentas = await ListarAsync(idUsuario, false, ct);
        return cuentas.OrderByDescending(x => x.Estado).ThenBy(x => x.NombreBanco).ThenBy(x => x.NombreCuenta).ToArray();
    }

    public async Task<IReadOnlyList<OpcionCuentaBancaria>> ParaReintegroAsync(int idLiquidacion, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var idUsuario = await conexion.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            SELECT l.idUsuarioSolicitante FROM finanzas.Liquidacion l
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = l.idTipoLiquidacion
            WHERE l.idLiquidacion = @idLiquidacion
                AND t.codigo IN ('VIATICO_OFICINA', 'VIATICO_EMPLEADO', 'CAJA_CHICA_CAR');
            """, new { idLiquidacion }, cancellationToken: ct));
        if (!idUsuario.HasValue)
            return [];

        return (await ListarAsync(idUsuario.Value, true, ct)).OrderBy(x => x.NombreCuenta).ThenBy(x => x.NumeroCuenta)
            .Select(x => new OpcionCuentaBancaria(x.IdUsuarioCuentaBancaria, x.NombreCuenta, x.NumeroCuenta, x.NombreBanco,
                $"{x.NombreCuenta} - {x.NumeroCuenta} - {x.NombreBanco}")).ToArray();
    }

    public async Task<CuentaBancaria> CrearAsync(int idUsuario, DatosCuentaBancaria datos, CancellationToken ct)
    {
        var normalizados = Normalizar(datos);
        var banco = await BuscarBancoAsync(normalizados.IdBanco, ct);
        const string sql = """
            INSERT finanzas.UsuarioCuentaBancaria (idUsuario, idBanco, numeroCuenta, tipoCuenta, nombreCuenta, moneda, estado)
            OUTPUT INSERTED.idUsuarioCuentaBancaria, INSERTED.idBanco, INSERTED.numeroCuenta, INSERTED.tipoCuenta,
                INSERTED.nombreCuenta, INSERTED.moneda, INSERTED.estado
            VALUES (@idUsuario, @IdBanco, @NumeroCuenta, @TipoCuenta, @NombreCuenta, @Moneda, 1);
            """;
        await using var conexion = conexiones.CreateConnection();
        var fila = await GuardarAsync(conexion, sql, Parametros(idUsuario, null, normalizados), ct);
        return fila!.ConBanco(banco.Nombre);
    }

    public async Task<CuentaBancaria?> EditarAsync(int idUsuario, int idCuenta, DatosCuentaBancaria datos, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var existe = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT 1 FROM finanzas.UsuarioCuentaBancaria WHERE idUsuario = @idUsuario AND idUsuarioCuentaBancaria = @idCuenta;
            """, new { idUsuario, idCuenta }, cancellationToken: ct));
        if (!existe.HasValue)
            return null;

        var normalizados = Normalizar(datos);
        var banco = await BuscarBancoAsync(normalizados.IdBanco, ct);
        const string sql = """
            UPDATE finanzas.UsuarioCuentaBancaria SET idBanco = @IdBanco, numeroCuenta = @NumeroCuenta,
                tipoCuenta = @TipoCuenta, nombreCuenta = @NombreCuenta, moneda = @Moneda
            OUTPUT INSERTED.idUsuarioCuentaBancaria, INSERTED.idBanco, INSERTED.numeroCuenta, INSERTED.tipoCuenta,
                INSERTED.nombreCuenta, INSERTED.moneda, INSERTED.estado
            WHERE idUsuario = @idUsuario AND idUsuarioCuentaBancaria = @idCuenta;
            """;
        var fila = await GuardarAsync(conexion, sql, Parametros(idUsuario, idCuenta, normalizados), ct);
        return fila?.ConBanco(banco.Nombre);
    }

    public async Task<CuentaBancaria?> CambiarEstadoAsync(int idUsuario, int idCuenta, bool estado, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var bancos = await BancosAsync(ct);
        var fila = await conexion.QuerySingleOrDefaultAsync<FilaCuenta>(new CommandDefinition("""
            UPDATE finanzas.UsuarioCuentaBancaria SET estado = @estado
            OUTPUT INSERTED.idUsuarioCuentaBancaria, INSERTED.idBanco, INSERTED.numeroCuenta, INSERTED.tipoCuenta,
                INSERTED.nombreCuenta, INSERTED.moneda, INSERTED.estado
            WHERE idUsuario = @idUsuario AND idUsuarioCuentaBancaria = @idCuenta;
            """, new { idUsuario, idCuenta, estado }, cancellationToken: ct));
        return fila is not null && bancos.TryGetValue(fila.IdBanco, out var banco) ? fila.ConBanco(banco.Nombre) : null;
    }

    private async Task<CuentaBancaria[]> ListarAsync(int idUsuario, bool soloActivas, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var filas = (await conexion.QueryAsync<FilaCuenta>(new CommandDefinition("""
            SELECT idUsuarioCuentaBancaria, idBanco, numeroCuenta, tipoCuenta, nombreCuenta, moneda, estado
            FROM finanzas.UsuarioCuentaBancaria WHERE idUsuario = @idUsuario AND (@soloActivas = 0 OR estado = 1);
            """, new { idUsuario, soloActivas }, cancellationToken: ct))).AsList();
        if (filas.Count == 0)
            return [];
        var bancos = await BancosAsync(ct);
        return filas.Where(x => bancos.ContainsKey(x.IdBanco)).Select(x => x.ConBanco(bancos[x.IdBanco].Nombre)).ToArray();
    }

    private async Task<Dictionary<int, Banco>> BancosAsync(CancellationToken ct)
    {
        var referencias = await erp.GetAsync<ReferenciasBancos>("api/internal/finanzas/listados-liquidaciones", ct);
        return referencias?.Banco?.ToDictionary(x => x.IdBanco)
            ?? throw new ExternalServiceUnavailableException("No se pudo consultar el catálogo de bancos de Administración.");
    }

    private async Task<Banco> BuscarBancoAsync(int idBanco, CancellationToken ct) =>
        (await BancosAsync(ct)).GetValueOrDefault(idBanco)
        ?? throw new CuentaBancariaInvalidaException("El banco seleccionado no existe.");

    private static DatosCuentaBancaria Normalizar(DatosCuentaBancaria datos)
    {
        var numero = datos.NumeroCuenta?.Trim();
        var nombre = datos.NombreCuenta?.Trim();
        var tipo = datos.TipoCuenta?.Trim().ToUpperInvariant();
        var moneda = datos.Moneda?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(numero) || numero.Length > 50)
            throw new CuentaBancariaInvalidaException("Ingresa un número de cuenta de hasta 50 caracteres.");
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Length > 150)
            throw new CuentaBancariaInvalidaException("Ingresa un nombre de cuenta de hasta 150 caracteres.");
        if (tipo is null || !TiposCuenta.Contains(tipo))
            throw new CuentaBancariaInvalidaException("El tipo de cuenta no es válido.");
        if (moneda is null || !Monedas.Contains(moneda))
            throw new CuentaBancariaInvalidaException("La moneda seleccionada no es válida.");
        return new(datos.IdBanco, numero, tipo, nombre, moneda);
    }

    private static object Parametros(int idUsuario, int? idCuenta, DatosCuentaBancaria datos) =>
        new { idUsuario, idCuenta, datos.IdBanco, datos.NumeroCuenta, datos.TipoCuenta, datos.NombreCuenta, datos.Moneda };

    private static async Task<FilaCuenta?> GuardarAsync(DbConnection conexion, string sql, object parametros, CancellationToken ct)
    {
        try
        {
            return await conexion.QuerySingleOrDefaultAsync<FilaCuenta>(new CommandDefinition(sql, parametros, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new CuentaBancariaInvalidaException("Ya tienes registrado ese número de cuenta.");
        }
    }

    private sealed record Banco(int IdBanco, string Nombre, int IdPais, int Estado);
    private sealed record ReferenciasBancos(Banco[] Banco);
    private sealed record FilaCuenta(int IdUsuarioCuentaBancaria, int IdBanco, string NumeroCuenta, string TipoCuenta, string NombreCuenta,
        string Moneda, bool Estado)
    {
        public CuentaBancaria ConBanco(string banco) => new(IdUsuarioCuentaBancaria, IdBanco, banco, NumeroCuenta, TipoCuenta, NombreCuenta, Moneda, Estado);
    }
}
