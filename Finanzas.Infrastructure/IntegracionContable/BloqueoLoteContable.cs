using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Finanzas.Infrastructure.IntegracionContable;

internal sealed class BloqueoLoteContable(DatabaseFacade baseDatos, string recurso) : IAsyncDisposable
{
    internal static async Task<BloqueoLoteContable> AdquirirAsync(DatabaseFacade baseDatos, int idLote, CancellationToken ct)
    {
        var recurso = FormattableString.Invariant($"Finanzas:IntegracionContable:{idLote}");
        await baseDatos.OpenConnectionAsync(ct);
        try
        {
            var resultado = await baseDatos.GetDbConnection().ExecuteScalarAsync<int>(new CommandDefinition("""
                DECLARE @resultado int;
                EXEC @resultado=sys.sp_getapplock @Resource=@Recurso,@LockMode='Exclusive',@LockOwner='Session',@LockTimeout=0;
                SELECT @resultado;
                """, new { Recurso = recurso }, baseDatos.CurrentTransaction?.GetDbTransaction(), cancellationToken: ct));
            if (resultado < 0)
                throw new InvalidOperationException("El lote está siendo procesado por otra solicitud. Actualiza su estado antes de reintentar.");
            return new(baseDatos, recurso);
        }
        catch
        {
            await baseDatos.CloseConnectionAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var conexion = (SqlConnection)baseDatos.GetDbConnection();
        try
        {
            if (conexion.State == ConnectionState.Open)
                await conexion.ExecuteAsync(new CommandDefinition(
                    "EXEC sys.sp_releaseapplock @Resource=@Recurso,@LockOwner='Session';",
                    new { Recurso = recurso }, baseDatos.CurrentTransaction?.GetDbTransaction(), commandTimeout: 5));
        }
        catch (SqlException)
        {
            SqlConnection.ClearPool(conexion);
        }
        finally
        {
            await baseDatos.CloseConnectionAsync();
        }
    }
}
