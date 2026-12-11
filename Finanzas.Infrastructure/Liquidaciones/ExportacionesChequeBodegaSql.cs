using Dapper;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql : IExportacionesChequeBodega
{
    public async Task<DatosExportacionChequeBodega?> LeerExportacionAsync(int idCheque, int idUsuario, bool cargaGp, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var cheque = await conexion.QuerySingleOrDefaultAsync<ChequeExportable>(new CommandDefinition("""
            SELECT c.numeroCheque,c.montoCheque,c.fechaAsignacion,c.idEstado,c.idUbicacion
            FROM finanzas.Cheque c JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=c.idTipoLiquidacion
            WHERE c.idCheque=@IdCheque AND t.codigo='VIATICO_BODEGA';
            """, new { IdCheque = idCheque }, cancellationToken: ct));
        if (cheque is null)
            return null;
        var cerrado = cheque.IdEstado == 1204;
        if (cargaGp && !cerrado)
            throw new EscrituraChequeInvalidaException("La carga GP solo está disponible para cheques cerrados y validados por Finanzas.");

        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        var codigo = cheque.IdUbicacion.HasValue
            ? referencias["Ubicacion"]?.AsArray().FirstOrDefault(x =>
                x?["idUbicacion"]?.GetValue<int>() == cheque.IdUbicacion)?["codigoUbicacion"]?.ToString()
            : null;
        var elaborado = referencias["Usuario"]?.AsArray().FirstOrDefault(x =>
            x?["idUsuario"]?.GetValue<int>() == idUsuario)?["nombre"]?.GetValue<string>() ?? string.Empty;
        using var resultado = await EjecutarAsync(conexion, "finanzas.sp_ViaticosBodega_ReporteFacturasCheque",
            new DynamicParameters(new { IdCheque = idCheque }), ct, referencias);
        return new(cheque.NumeroCheque, cheque.MontoCheque, cheque.FechaAsignacion, cerrado,
            (codigo ?? "BOD").Trim().ToUpperInvariant(), elaborado,
            (await resultado.ReadAsync<FacturaReporteChequeBodega>()).AsList());
    }

    private sealed record ChequeExportable(string NumeroCheque, decimal MontoCheque, DateTime FechaAsignacion, int IdEstado, int? IdUbicacion);
}
