using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Catalogos;

internal sealed partial class CuentasContablesSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion,
    ILogger<CuentasContablesSql> logger) : ICuentasContables
{
    private sealed record Ubicacion(int IdUbicacion, string CodigoUbicacion, string Nombre, int IdTipoUbicacion, int Estado);
    private sealed record Cuenta(int IdCuentaContable, int IdUbicacion, string NumeroCuenta, string DescripcionCuenta, string Tipo, bool Estado);

    private const string Desde = """
        FROM finanzas.CuentaContable c
        INNER JOIN OPENJSON(@Ubicaciones) WITH (IdUbicacion int, Nombre nvarchar(256), IdTipoUbicacion int, Estado int) u
            ON u.IdUbicacion=c.idUbicacion
        """;
    private const string Columnas = "c.idCuentaContable,c.idUbicacion,c.numeroCuenta,c.descripcionCuenta,c.tipo,c.estado";

    public async Task<CatalogoPagina<CuentaContableItem>> ListarAsync(int page, int pageSize, int? idUbicacion, string? search,
        string? destino, CancellationToken ct)
    {
        var ubicaciones = await ObtenerUbicacionesAsync(idUbicacion, ct);
        var visibles = ubicaciones.Where(ubicacion => destino switch
        {
            "RESTAURANTE" or "BODEGA" or "OFICINA" => Destino(ubicacion.IdTipoUbicacion) == destino,
            _ => true
        }).ToDictionary(x => x.IdUbicacion);
        const string filtro = "WHERE @Busqueda IS NULL OR CHARINDEX(@Busqueda,c.numeroCuenta)>0 OR CHARINDEX(@Busqueda,c.descripcionCuenta)>0";
        await using var conexion = conexiones.CreateConnection();
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT COUNT(*) {Desde} {filtro};
            SELECT {Columnas} {Desde} {filtro}
            ORDER BY u.Nombre,c.numeroCuenta,c.idCuentaContable OFFSET @Offset ROWS FETCH NEXT @Tamano ROWS ONLY;
            """, new { Ubicaciones = JsonSerializer.Serialize(visibles.Values), Busqueda = search, Offset = (long)(page - 1) * pageSize,
                Tamano = pageSize }, cancellationToken: ct));
        var total = await resultado.ReadSingleAsync<int>();
        var items = (await resultado.ReadAsync<Cuenta>()).Select(cuenta => Mapear(cuenta, visibles[cuenta.IdUbicacion], [], null)).ToArray();
        return new(items, page, pageSize, total, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
    }

    public async Task<CuentaContableItem?> ObtenerAsync(int id, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var cuenta = await LeerCuentaAsync(conexion, null, id, ct);
        if (cuenta is null) return null;
        var ubicacion = (await ObtenerUbicacionesAsync(cuenta.IdUbicacion, ct)).SingleOrDefault();
        return ubicacion is null ? null : await LeerDetalleAsync(conexion, null, cuenta, ubicacion, ct);
    }

    private static Task<Cuenta?> LeerCuentaAsync(DbConnection conexion, DbTransaction? tx, int id, CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<Cuenta>(new CommandDefinition($"""
            SELECT {Columnas} FROM finanzas.CuentaContable c WHERE c.idCuentaContable=@Id;
            """, new { Id = id }, tx, cancellationToken: ct));

    private static async Task<CuentaContableItem> LeerDetalleAsync(DbConnection conexion, DbTransaction? tx, Cuenta cuenta,
        Ubicacion ubicacion, CancellationToken ct)
    {
        using var resultado = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT d.idDescripcionLiquidacion,d.nombre
            FROM finanzas.TipoGastoCuentaContable t INNER JOIN finanzas.DescripcionLiquidacion d
                ON d.idDescripcionLiquidacion=t.idDescripcionLiquidacion
            WHERE t.idCuentaContable=@Id ORDER BY d.nombre;
            SELECT TOP(1) idUnidadOrganizacional FROM finanzas.TipoGastoCuentaContable WHERE idCuentaContable=@Id;
            """, new { Id = cuenta.IdCuentaContable }, tx, cancellationToken: ct));
        var tipos = (await resultado.ReadAsync<TipoGastoVinculado>()).AsList();
        var unidad = await resultado.ReadSingleOrDefaultAsync<int?>();
        return Mapear(cuenta, ubicacion, tipos, unidad);
    }

    public async Task<IReadOnlyList<CatalogoOpcion>> SeleccionarCuentasAsync(CancellationToken ct)
    {
        var ubicaciones = await ObtenerUbicacionesAsync(null, ct);
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<CatalogoOpcion>(new CommandDefinition($"""
            SELECT c.idCuentaContable AS Value,CONCAT(u.Nombre,N' - ',c.numeroCuenta) AS Label
            {Desde} WHERE c.estado=1 AND u.Estado=1 ORDER BY u.Nombre,c.numeroCuenta;
            """, new { Ubicaciones = JsonSerializer.Serialize(ubicaciones) }, cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<CatalogoOpcion>> SeleccionarUbicacionesAsync(string destino, CancellationToken ct)
    {
        destino = destino.Trim().ToUpperInvariant() is "RESTAURANTE" or "BODEGA" ? destino.Trim().ToUpperInvariant() : "OFICINA";
        var ubicaciones = await ObtenerUbicacionesAsync(null, ct);
        return ubicaciones.Where(x => x.Estado == 1 && Destino(x.IdTipoUbicacion) == destino)
            .Select(x =>
            {
                var numerico = int.TryParse(x.CodigoUbicacion, out var codigo);
                var serie = numerico ? codigo.ToString("00", CultureInfo.InvariantCulture) : x.CodigoUbicacion;
                var etiqueta = destino == "RESTAURANTE" ? $"TB{serie} - {x.Nombre}" : $"{x.CodigoUbicacion} - {x.Nombre}";
                return (Orden: numerico ? codigo : int.MaxValue, Opcion: new CatalogoOpcion(x.IdUbicacion, etiqueta));
            }).OrderBy(x => x.Orden).Select(x => x.Opcion).ToArray();
    }

    public async Task<IReadOnlyList<CatalogoOpcion>> SeleccionarTiposGastoAsync(string destino, CancellationToken ct)
    {
        var tipo = string.Equals(destino, "BODEGA", StringComparison.OrdinalIgnoreCase) ? "VIATICO_BODEGA" : "VIATICO_OFICINA";
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<CatalogoOpcion>(new CommandDefinition("""
            SELECT d.idDescripcionLiquidacion AS Value,d.nombre AS Label FROM finanzas.DescripcionLiquidacion d
            WHERE d.estado=1 AND d.idTipoLiquidacion=(SELECT TOP(1) idTipoLiquidacion FROM finanzas.TipoLiquidacion WHERE codigo=@Tipo)
            ORDER BY d.nombre;
            """, new { Tipo = tipo }, cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<CatalogoOpcion>> SeleccionarDepartamentosAsync(CancellationToken ct) =>
        await administracion.GetAsync<CatalogoOpcion[]>("api/internal/finanzas/cuentas-contables/departamentos", ct)
        ?? throw new ExternalServiceUnavailableException("Administración no devolvió los departamentos de Cuentas Contables.");

    public async Task<IReadOnlyList<CuentaContableViatico>> SeleccionarCuentasOficinaAsync(CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var cuentas = (await conexion.QueryAsync<CuentaContableViatico>(new CommandDefinition("""
            SELECT idCuentaContable,idUbicacion,numeroCuenta,descripcionCuenta
            FROM finanzas.CuentaContable WHERE estado=1 AND tipo='OFICINA';
            """, cancellationToken: ct))).AsList();
        if (cuentas.Count == 0)
            return [];

        var ubicaciones = (await ObtenerUbicacionesAsync(null, ct)).ToDictionary(x => x.IdUbicacion, x => x.Nombre);
        return cuentas.Where(x => ubicaciones.ContainsKey(x.IdUbicacion))
            .OrderBy(x => ubicaciones[x.IdUbicacion]).ThenBy(x => x.NumeroCuenta)
            .Select(x => x with { Label = $"{x.DescripcionCuenta} - {x.NumeroCuenta}" }).ToArray();
    }

    public async Task<IReadOnlyList<CuentaContableViatico>> SeleccionarCuentasBodegaAsync(int idUbicacion, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<CuentaContableViatico>(new CommandDefinition("""
            SELECT idCuentaContable,idUbicacion,numeroCuenta,descripcionCuenta
            FROM finanzas.CuentaContable WHERE idUbicacion=@IdUbicacion AND estado=1
            ORDER BY numeroCuenta;
            """, new { IdUbicacion = idUbicacion }, cancellationToken: ct))).AsList();
    }

    private async Task<Ubicacion[]> ObtenerUbicacionesAsync(int? id, CancellationToken ct) =>
        await administracion.GetAsync<Ubicacion[]>("api/internal/finanzas/cuentas-contables/ubicaciones" +
            (id.HasValue ? FormattableString.Invariant($"?idUbicacion={id.Value}") : string.Empty), ct)
        ?? throw new ExternalServiceUnavailableException("Administración no devolvió las ubicaciones de Cuentas Contables.");

    private static string Destino(int tipo) => tipo switch { 1 => "RESTAURANTE", 2 => "BODEGA", _ => "OFICINA" };

    private static CuentaContableItem Mapear(Cuenta cuenta, Ubicacion ubicacion, IReadOnlyList<TipoGastoVinculado> tipos, int? unidad) =>
        new(cuenta.IdCuentaContable, cuenta.IdUbicacion, ubicacion.CodigoUbicacion, ubicacion.Nombre, Destino(ubicacion.IdTipoUbicacion),
            cuenta.NumeroCuenta, cuenta.DescripcionCuenta, cuenta.Estado ? 1 : 0, tipos, unidad);
}
