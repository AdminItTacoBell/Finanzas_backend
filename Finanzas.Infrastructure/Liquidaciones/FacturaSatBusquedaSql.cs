using System.Data;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed class FacturaSatBusquedaSql(IFinanceDbConnectionFactory conexiones) : IFacturaSatBusqueda
{
    private const int ChequeAsignado = 1200;
    private const int ChequeEnUso = 1201;
    private const string TodosLosCampos = """
        (@Patron IS NULL OR f.numeroFactura LIKE @Patron OR f.serie LIKE @Patron
            OR f.nitEmisor LIKE @Patron OR f.nombreEmisor LIKE @Patron)
        """;

    public async Task<IReadOnlyList<FacturaSatEncontrada>> BuscarCajaChicaAsync(string? termino, CancellationToken ct)
    {
        var hoy = DateTime.UtcNow.Date;
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
        var minimo = hoy.AddDays(-10) > inicioMes ? hoy.AddDays(-10) : inicioMes;
        await using var conexion = conexiones.CreateConnection();
        return await BuscarAsync(conexion, termino, minimo, inicioMes.AddMonths(1).AddDays(-1), 20, TodosLosCampos, ct);
    }

    public async Task<IReadOnlyList<FacturaSatEncontrada>> BuscarOficinaAsync(string? termino, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        return await BuscarAsync(conexion, termino, null, null, 20, TodosLosCampos, ct);
    }

    public async Task<IReadOnlyList<FacturaSatEncontrada>> BuscarBodegaAsync(int usuario, int? cheque, string? termino, CancellationToken ct)
    {
        termino = termino?.Trim();
        if (termino is not { Length: >= 3 }) return [];
        await using var conexion = conexiones.CreateConnection();
        var asignacion = await conexion.QuerySingleOrDefaultAsync<RangoCheque>(new CommandDefinition("""
            SELECT TOP(1) fechaAsignacion,fechaVencimiento,fechaLimiteRegistro FROM finanzas.Cheque c
            WHERE c.idUsuarioAsignado=@Usuario AND (@Cheque IS NULL OR c.idCheque=@Cheque)
                AND c.idEstado IN (@Asignado,@EnUso)
                AND c.idTipoLiquidacion=(SELECT TOP(1) idTipoLiquidacion FROM finanzas.TipoLiquidacion
                    WHERE estado=1 AND codigo='VIATICO_BODEGA')
            ORDER BY CASE WHEN c.idEstado=@EnUso THEN 1 ELSE 0 END DESC,c.fechaAsignacion DESC;
            """, new { Usuario = usuario, Cheque = cheque, Asignado = ChequeAsignado, EnUso = ChequeEnUso }, cancellationToken: ct));
        if (asignacion is null ||
            (asignacion.FechaLimiteRegistro ?? asignacion.FechaVencimiento)?.Date < DateTime.UtcNow.AddHours(-6).Date)
            return [];

        var filtro = termino.All(char.IsDigit) ? "(f.numeroFactura LIKE @Patron OR f.nitEmisor LIKE @Patron)"
            : termino.Any(char.IsLetter) && termino.Any(char.IsDigit) ? "f.serie LIKE @Patron"
            : "(f.nombreEmisor LIKE @Patron OR f.serie LIKE @Patron)";
        return await BuscarAsync(conexion, termino, asignacion.FechaAsignacion.Date, asignacion.FechaVencimiento?.Date, 10, filtro, ct);
    }

    private static async Task<IReadOnlyList<FacturaSatEncontrada>> BuscarAsync(IDbConnection conexion, string? termino,
        DateTime? desde, DateTime? hasta, int maximo, string filtro, CancellationToken ct)
    {
        var patron = string.IsNullOrWhiteSpace(termino) ? null : termino.Trim() + "%";
        if (patron is not null && filtro == TodosLosCampos) patron = "%" + patron;
        var parametros = new DynamicParameters(new { Patron = patron, Maximo = maximo });
        parametros.Add("Desde", desde, DbType.Date);
        parametros.Add("Hasta", hasta, DbType.Date);
        var filas = await conexion.QueryAsync<FacturaSatEncontrada>(new CommandDefinition($"""
            SELECT TOP(@Maximo) f.idFacturaSat,f.serie,f.numeroFactura,f.fechaEmision,f.nitEmisor,f.nombreEmisor,f.montoTotal,f.estadoSat,
                CONVERT(bit, CASE WHEN EXISTS(
                    SELECT 1 FROM finanzas.LiquidacionDetalle d WHERE d.idFacturaSat=f.idFacturaSat
                ) THEN 1 ELSE 0 END) AS YaUtilizada
            FROM finanzas.FacturaSat f
            WHERE f.estadoInterno=1 AND (@Desde IS NULL OR f.fechaEmision>=@Desde)
                AND (@Hasta IS NULL OR f.fechaEmision<=@Hasta) AND {filtro}
            ORDER BY f.fechaEmision DESC,f.idFacturaSat DESC;
            """, parametros, cancellationToken: ct));
        return filas.AsList();
    }

    private sealed record RangoCheque(DateTime FechaAsignacion, DateTime? FechaVencimiento, DateTime? FechaLimiteRegistro);
}
