using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Finanzas.Application.Common;

namespace Finanzas.Infrastructure.Auditoria;

internal static class AuditoriaFinancieraSql
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static Task RegistrarAsync(DbConnection conexion, DbTransaction? transaccion, ContextoOperacion solicitud,
        string modulo, string entidad, string idRegistro, string accion, string descripcion, object? estadoNuevo,
        CancellationToken ct, object? estadoAnterior = null, object? detalle = null)
    {
        const string sql = """
            INSERT finanzas.AuditoriaFinanciera
                (modulo, entidad, idRegistro, accion, descripcion, estadoAnteriorJson, estadoNuevoJson, detalleJson,
                    usuarioAccion, fechaAccion, ipOrigen, correlationId)
            VALUES (@Modulo, @Entidad, @IdRegistro, @Accion, @Descripcion, @EstadoAnteriorJson, @EstadoNuevoJson, @DetalleJson, @UsuarioId,
                SYSUTCDATETIME(), @IpOrigen, @CorrelationId);
            """;
        return conexion.ExecuteAsync(new CommandDefinition(sql, new
        {
            Modulo = modulo,
            Entidad = entidad,
            IdRegistro = idRegistro,
            Accion = accion,
            Descripcion = Recortar(descripcion, 500),
            EstadoAnteriorJson = estadoAnterior is null ? null : JsonSerializer.Serialize(estadoAnterior, Json),
            EstadoNuevoJson = estadoNuevo is null ? null : JsonSerializer.Serialize(estadoNuevo, Json),
            DetalleJson = detalle is null ? null : JsonSerializer.Serialize(detalle, Json),
            solicitud.UsuarioId,
            IpOrigen = Recortar(solicitud.IpOrigen, 45),
            CorrelationId = Recortar(solicitud.CorrelationId, 100)
        }, transaccion, cancellationToken: ct));
    }

    private static string? Recortar(string? valor, int maximo) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor[..Math.Min(valor.Length, maximo)];
}
