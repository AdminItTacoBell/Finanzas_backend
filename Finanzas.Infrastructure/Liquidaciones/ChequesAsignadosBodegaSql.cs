using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    private const string EstadosChequeOperables = "ASIGNADO,EN_USO,CIERRE_PENDIENTE,PENDIENTE_VALIDACION,PENDIENTE_VALIDACION_CIERRE,CIERRE_RECHAZADO,RECHAZADO_CIERRE";

    public async Task<IReadOnlyList<ChequeAsignadoBodega>> ChequesAsignadosBodegaAsync(int idUsuario, bool soloCierresPendientes, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = new
        {
            IdUsuarioAsignado = idUsuario,
            EstadosCsv = EstadosChequeOperables,
            AdministracionJson = JsonSerializer.Serialize(new
            {
                Banco = referencias.Banco.Select(x => new { idBanco = x.IdBanco, nombre = x.Nombre }),
                Ubicacion = referencias.Ubicacion.Select(x => new { idUbicacion = x.IdUbicacion, nombre = x.Nombre, idTipoUbicacion = x.IdTipoUbicacion })
            })
        };
        await using var conexion = conexiones.CreateConnection();
        var activo = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM finanzas.TipoLiquidacion WHERE estado=1 AND codigo='VIATICO_BODEGA';
            """, cancellationToken: ct));
        if (activo == 0)
            throw new ExternalServiceUnavailableException("No existe un tipo de liquidación activo para Viáticos Bodega.");

        try
        {
            var cheques = await conexion.QueryAsync<ChequeAsignadoBodega>(new CommandDefinition("finanzas.sp_ViaticosBodega_ChequesResumen",
                parametros, commandType: CommandType.StoredProcedure, cancellationToken: ct));
            if (!soloCierresPendientes)
                return cheques.AsList();

            var limite = DateTime.UtcNow.AddHours(-6).Date.AddDays(3);
            return cheques.Where(x => x.EstadoCheque is not ("ASIGNADO" or "EN_USO") ||
                (x.FechaLimiteRegistro ?? x.FechaVencimiento)?.Date <= limite).ToArray();
        }
        catch (SqlException ex) when (ex.Number is 2812 or 208 or 207 or 201 or 8144 or 8145)
        {
            throw new ExternalServiceUnavailableException("La consulta de cheques asignados aún no está disponible en Finanzas.", ex);
        }
    }

    public async Task<ComprobanteCierreCheque?> ComprobanteBodegaAsync(int idCheque, int idUsuario, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var ruta = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP(1) cc.fotoComprobante FROM finanzas.CierreCheque cc
            JOIN finanzas.Cheque c ON c.idCheque=cc.idCheque
            WHERE c.idCheque=@IdCheque AND c.idUsuarioAsignado=@IdUsuario;
            """, new { IdCheque = idCheque, IdUsuario = idUsuario }, cancellationToken: ct));
        return archivos.Firmar(ruta, idCheque, ct);
    }
}
