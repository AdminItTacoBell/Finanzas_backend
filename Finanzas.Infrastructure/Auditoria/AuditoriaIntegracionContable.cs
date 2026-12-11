using System.Text.Json;
using System.Text.Json.Serialization;
using Finanzas.Application.Common;
using Finanzas.Domain.Auditoria;
using Finanzas.Infrastructure.IntegracionContable;

namespace Finanzas.Infrastructure.Auditoria;

internal sealed class AuditoriaIntegracionContable(IntegracionContableDbContext datos, ContextoOperacion solicitud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal void Registrar(string modulo, string entidad, string idRegistro, string accion, int? usuario,
        string descripcion, object? estadoAnterior = null, object? estadoNuevo = null, object? detalle = null)
    {
        datos.AuditoriasFinancieras.Add(new AuditoriaFinanciera
        {
            Modulo = modulo,
            Entidad = entidad,
            IdRegistro = idRegistro,
            Accion = accion,
            Descripcion = Recortar(descripcion, 500),
            UsuarioAccion = usuario ?? solicitud.UsuarioId,
            FechaAccion = DateTime.UtcNow,
            IpOrigen = Recortar(solicitud.IpOrigen, 45),
            CorrelationId = Recortar(solicitud.CorrelationId, 100),
            EstadoAnteriorJson = Serializar(estadoAnterior),
            EstadoNuevoJson = Serializar(estadoNuevo),
            DetalleJson = Serializar(detalle)
        });
    }

    private static string? Serializar(object? valor) => valor is null ? null : JsonSerializer.Serialize(valor, Json);
    private static string? Recortar(string? valor, int maximo) => valor is null ? null : valor[..Math.Min(valor.Length, maximo)];
}
