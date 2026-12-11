using System.Data;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql
{
    private static readonly JsonSerializerOptions JsonLote = new(JsonSerializerDefaults.Web);

    public async Task<SalidaLoteGenerada> GenerarAsync(TipoSalidaLote tipo, GenerarSalidaLote solicitud, ContextoOperacion actor, CancellationToken ct)
    {
        if (solicitud.IdsLiquidacionReintegro is not { Count: > 0 } ids)
            throw new SalidaLoteInvalidaException("Debes seleccionar al menos un reintegro para generar el lote.");
        if (ids.Any(x => x <= 0) || ids.Distinct().Count() != ids.Count)
            throw new SalidaLoteInvalidaException("La selección contiene reintegros repetidos o inválidos.");
        var usuario = actor.UsuarioId ?? throw new UnauthorizedAccessException("La sesión no identifica al usuario.");
        var caja = tipo == TipoSalidaLote.CajaChica;
        var tipoSalida = caja ? "CAJA_CHICA_RESTAURANTE" : "VIATICO_OFICINA";
        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        var usuarios = (referencias["Usuario"]?.Deserialize<AutorLote[]>(JsonLote) ?? []).ToDictionary(x => x.IdUsuario, x => x.Nombre);
        var ubicaciones = (referencias["Ubicacion"]?.Deserialize<SedeLote[]>(JsonLote) ?? []).ToDictionary(x => x.IdUbicacion, x => x.Nombre);
        if (!usuarios.ContainsKey(usuario))
            throw new ExternalServiceUnavailableException("Administración no devolvió al usuario que genera el lote.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var candidatos = await conexion.QueryAsync<ReintegroParaLote>(new CommandDefinition("""
            SELECT l.idLiquidacion,r.idLiquidacionReintegro,r.montoReintegro,l.idUbicacion,l.idUsuarioSolicitante
            FROM finanzas.LiquidacionReintegro r WITH (UPDLOCK,HOLDLOCK)
            JOIN finanzas.Liquidacion l WITH (UPDLOCK,HOLDLOCK) ON l.idLiquidacion=r.idLiquidacion
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            JOIN OPENJSON(@Ids) i ON r.idLiquidacionReintegro=CONVERT(int,i.value)
            WHERE (t.codigo=@TipoSalida OR (@Caja=0 AND t.codigo IN ('VIATICO_EMPLEADO','CAJA_CHICA_CAR')))
              AND (l.idEstadoActual IN (1005,1008,1009,1010) OR (@Caja=1 AND l.idEstadoActual=1007))
              AND r.idEstado IN (1300,1301)
              AND NOT EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                  WHERE d.idLiquidacionReintegro=r.idLiquidacionReintegro);
            """, new { Ids = JsonSerializer.Serialize(ids), TipoSalida = tipoSalida, Caja = caja }, transaccion, cancellationToken: ct));
        string NombreUbicacion(ReintegroParaLote x) =>
            x.IdUbicacion is int id ? ubicaciones.GetValueOrDefault(id) ?? "Sin ubicacion" : "Sin ubicacion";
        var filas = candidatos.Where(x => usuarios.ContainsKey(x.IdUsuarioSolicitante))
            .OrderBy(NombreUbicacion)
            .ThenBy(x => usuarios[x.IdUsuarioSolicitante]).ToArray();
        if (filas.Length != ids.Count)
            throw new SalidaLoteInvalidaException("Uno o más reintegros seleccionados ya no están disponibles para generar el lote.");

        var ahora = DateTime.UtcNow;
        var prefijo = caja ? "LCR" : "LVO";
        var numeroLote = FormattableString.Invariant($"{prefijo}-{ahora:yyyyMMddHHmmssfff}");
        var observaciones = LimitarTexto(solicitud.Observaciones?.Trim(), 300);
        var monto = filas.Sum(x => x.MontoReintegro);
        var idLote = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.LiquidacionSalidaLote
                (tipoSalida,numeroLote,montoTotal,cantidadRegistros,generadoPor,fechaGeneracion,observaciones,idEstado)
            OUTPUT INSERTED.idLiquidacionSalidaLote
            VALUES (@TipoSalida,@NumeroLote,@Monto,@Cantidad,@Usuario,@Ahora,@Observaciones,1350);
            """, new { NumeroLote = numeroLote, Monto = monto, Cantidad = filas.Length, Usuario = usuario,
                Ahora = ahora, Observaciones = observaciones, TipoSalida = tipoSalida }, transaccion, cancellationToken: ct));

        await conexion.ExecuteAsync(new CommandDefinition("""
            INSERT finanzas.LiquidacionSalidaLoteDetalle (idLiquidacionSalidaLote,idLiquidacion,idLiquidacionReintegro,montoIncluido,idEstado)
            SELECT @IdLote,idLiquidacion,idLiquidacionReintegro,montoReintegro,1400
            FROM OPENJSON(@Filas) item
            CROSS APPLY OPENJSON(item.value) WITH (idLiquidacion int,idLiquidacionReintegro int,montoReintegro decimal(18,2))
            ORDER BY CONVERT(int,item.[key]);

            UPDATE r SET idEstado=1302
            FROM finanzas.LiquidacionReintegro r
            JOIN finanzas.LiquidacionSalidaLoteDetalle d ON d.idLiquidacionReintegro=r.idLiquidacionReintegro
            WHERE d.idLiquidacionSalidaLote=@IdLote;

            UPDATE l SET idEstadoActual=1009,modificadoPor=@Usuario,fechaModificado=@Ahora
            FROM finanzas.Liquidacion l
            WHERE EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                WHERE d.idLiquidacionSalidaLote=@IdLote AND d.idLiquidacion=l.idLiquidacion);

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            SELECT DISTINCT idLiquidacion,1009,CONCAT('Liquidacion incluida en lote ',@NumeroLote,'.'),@Usuario,@Ahora
            FROM finanzas.LiquidacionSalidaLoteDetalle WHERE idLiquidacionSalidaLote=@IdLote;

            INSERT finanzas.LiquidacionAuditoria
                (idLiquidacion,tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT l.idLiquidacion,'Liquidacion',CONVERT(varchar(20),l.idLiquidacion),'AGREGAR_A_LOTE',
                (SELECT l.idLiquidacion,l.idTipoLiquidacion,l.idCheque,l.idUbicacion,l.idUsuarioSolicitante,l.idUsuarioAprobador,
                    l.numeroLiquidacion,l.numeroParcial,l.fechaLiquidacion,l.montoTotal,l.montoAprobado,l.idEstadoActual,
                    l.observaciones,l.fechaEnvio,l.fechaAprobacion,l.fechaCierre,l.creadoPor,l.fechaCreado,l.modificadoPor,l.fechaModificado,
                    'EN_LOTE' AS estadoActual FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                CONCAT('Liquidacion incluida en salida por lote ',@NumeroLote,'.'),@Usuario,@Ahora,@IpOrigen,@Solicitud
            FROM finanzas.Liquidacion l
            WHERE EXISTS (SELECT 1 FROM finanzas.LiquidacionSalidaLoteDetalle d
                WHERE d.idLiquidacionSalidaLote=@IdLote AND d.idLiquidacion=l.idLiquidacion);

            INSERT finanzas.LiquidacionAuditoria
                (tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT 'LiquidacionSalidaLote',CONVERT(varchar(20),lote.idLiquidacionSalidaLote),'GENERAR_SALIDA_LOTE',
                (SELECT lote.idLiquidacionSalidaLote,lote.tipoSalida,lote.numeroLote,lote.archivoSalidaUrl AS archivoUrl,
                    lote.montoTotal,lote.cantidadRegistros,lote.generadoPor,lote.fechaGeneracion,lote.idEstado,lote.observaciones,
                    'GENERADO' AS estadoSalida FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                CONCAT('Salida por lote ',@NumeroLote,' generada para ',@Modulo,'.'),@Usuario,@Ahora,@IpOrigen,@Solicitud
            FROM finanzas.LiquidacionSalidaLote lote WHERE lote.idLiquidacionSalidaLote=@IdLote;
            """, new { IdLote = idLote, Filas = JsonSerializer.Serialize(filas, JsonLote), Usuario = usuario, Ahora = ahora,
                NumeroLote = numeroLote, IpOrigen = LimitarTexto(actor.IpOrigen, 50), Solicitud = JsonSerializer.Serialize(solicitud, JsonLote),
                Modulo = caja ? "caja chica restaurante" : "viaticos de oficina" },
            transaccion, cancellationToken: ct));

        var fondos = caja ? await AbonarFondosAsync(conexion, transaccion, idLote, actor, ct) : [];
        var detalle = await LeerDetalleSalidaAsync(conexion, tipo, idLote, ct, referencias, transaccion)
            ?? throw new ExternalServiceUnavailableException("No fue posible recuperar el lote generado.");
        await transaccion.CommitAsync(ct);
        var beneficiarios = filas.GroupBy(x => x.IdUsuarioSolicitante)
            .Select(g => new AvisoBeneficiarioLote(g.Key, g.Sum(x => x.MontoReintegro), NombreUbicacion(g.First()))).ToArray();
        return new(detalle, beneficiarios, fondos);
    }

    private static string? LimitarTexto(string? texto, int longitud) =>
        string.IsNullOrEmpty(texto) ? null : texto[..Math.Min(texto.Length, longitud)];

    private sealed record ReintegroParaLote(int IdLiquidacion, int IdLiquidacionReintegro, decimal MontoReintegro,
        int? IdUbicacion, int IdUsuarioSolicitante);
    private sealed record AutorLote(int IdUsuario, string Nombre);
    private sealed record SedeLote(int IdUbicacion, string Nombre);
}
