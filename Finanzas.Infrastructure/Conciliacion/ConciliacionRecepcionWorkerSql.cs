using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    private sealed record TrabajoArchivo(int Id, int Pais, int Usuario, int Archivo, int Intento, string Tiendas, string Proveedor);
    private sealed record OriginalRecibido(string Ruta, string Nombre, byte[] Huella, long Longitud, int EstadoArchivo);

    public async Task<bool> ProcesarSiguienteArchivoAsync(CancellationToken ct)
    {
        var token = Guid.NewGuid().ToString("N");
        await using var conexion = _conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        var trabajo = await conexion.QuerySingleOrDefaultAsync<TrabajoArchivo>(new CommandDefinition("""
            UPDATE finanzas.ConciliacionVenta SET idEstadoConciliacion=2005, etapaProcesamiento='ERROR_ARCHIVO',
                mensajeError=N'El guardado se interrumpió. El original se conserva. Usa Volver a comparar.',
                fechaFinProceso=SYSUTCDATETIME(),identificadorProceso=NULL,fechaBloqueoHasta=NULL
            WHERE versionConciliador='recepcion-async-1' AND estado=1 AND idEstadoConciliacion=2003
                AND intentosProcesamiento>=3 AND fechaBloqueoHasta<=SYSUTCDATETIME();

            DECLARE @tomado TABLE (Id int,Pais int,Usuario int,Archivo int,Intento int,Tiendas nvarchar(max),Proveedor varchar(20));
            WITH candidato AS (
                SELECT TOP(1) * FROM finanzas.ConciliacionVenta WITH (UPDLOCK,READPAST,READCOMMITTEDLOCK)
                WHERE estado=1 AND versionConciliador='recepcion-async-1'
                    AND idEstadoConciliacion IN (2002,2003) AND intentosProcesamiento<3
                    AND (fechaBloqueoHasta IS NULL OR fechaBloqueoHasta<=SYSUTCDATETIME())
                ORDER BY idConciliacionVenta
            )
            UPDATE candidato SET idEstadoConciliacion=2003,etapaProcesamiento='GUARDANDO_ARCHIVO',
                fechaInicioProceso=SYSUTCDATETIME(),fechaFinProceso=NULL,mensajeError=NULL,
                identificadorProceso=@Token,fechaBloqueoHasta=DATEADD(MINUTE,15,SYSUTCDATETIME()),
                intentosProcesamiento=intentosProcesamiento+1
            OUTPUT inserted.idConciliacionVenta,inserted.idPais,inserted.creadoPor,
                CONVERT(int,JSON_VALUE(inserted.parametrosJson,'$.archivoRecepcion')),
                inserted.intentosProcesamiento,inserted.alcanceTiendasJson,inserted.proveedor INTO @tomado;
            SELECT * FROM @tomado;
            """, new { Token = token }, cancellationToken: ct));
        if (trabajo is null) return false;

        var etapa = "permisos";
        try
        {
            var alcance = await ObtenerAlcanceTrabajoAsync(trabajo.Usuario, trabajo.Pais, trabajo.Tiendas, false, ct);
            etapa = "original";
            var original = await conexion.QuerySingleAsync<OriginalRecibido>(new CommandDefinition("""
                SELECT a.rutaArchivo AS Ruta,a.nombreArchivo AS Nombre,a.huellaArchivo AS Huella,
                    a.tamanoArchivoBytes AS Longitud,CONVERT(int,a.idEstadoValidacion) AS EstadoArchivo
                FROM finanzas.ConciliacionVentaArchivo a
                JOIN finanzas.ConciliacionVentaArchivoVinculo v ON v.idConciliacionVentaArchivo=a.idConciliacionVentaArchivo
                WHERE v.idConciliacionVenta=@Id AND a.idConciliacionVentaArchivo=@Archivo
                    AND a.idPais=@Pais AND a.proveedor=@Proveedor AND v.estado=1 AND a.estado=1;
                """, new { trabajo.Id, trabajo.Archivo, trabajo.Pais, trabajo.Proveedor }, cancellationToken: ct));
            var contenido = await _originales.LeerAsync(original.Ruta, checked((int)original.Longitud), ct);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(contenido), original.Huella))
                throw new InvalidDataException("El original no corresponde a la huella registrada.");
            etapa = "normalización";
            var (_, normalizado) = ConciliacionCrudoNormalizador.AnalyzeAndNormalize(original.Nombre, contenido, ct);
            if (normalizado.Proveedor != trabajo.Proveedor) throw new InvalidDataException("Adquirente inesperado.");
            var movimientos = SerializeMovements(normalizado, ct);
            etapa = "movimientos";
            var actor = new ContextoOperacion(trabajo.Usuario, null, null);
            await using var tx = await conexion.BeginTransactionAsync(ct);
            await GuardarMovimientosAsync(conexion, tx, trabajo.Id, trabajo.Archivo, alcance, actor, normalizado,
                movimientos, original.EstadoArchivo == 2102, token, ct);
            var tomado = await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.ConciliacionVenta SET idEstadoConciliacion=2000
                WHERE idConciliacionVenta=@Id AND identificadorProceso=@Token AND estado=1
                    AND idEstadoConciliacion=2003 AND fechaBloqueoHasta>SYSUTCDATETIME();
                """, new { trabajo.Id, Token = token }, tx, cancellationToken: ct));
            if (tomado != 1) return true;

            etapa = "consolidación";
            var (archivos, _, _) = await EjecutarAsync(conexion, tx, "finanzas.ConciliacionVentasConsolidar",
                [.. ParametrosAlcance(alcance), P("@IdConciliacion", trabajo.Id), P("@IdUsuario", trabajo.Usuario)], ct);
            var agregados = Convert.ToInt32(archivos.Single()["agregados"], CultureInfo.InvariantCulture);
            if (agregados > 0)
                await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_LOTE",
                    Id(trabajo.Id), "CONSOLIDAR_ORIGINALES", "Se incluyeron originales validados del periodo y su frontera de liquidación.",
                    new { IdConciliacion = trabajo.Id, ArchivosAgregados = agregados }, ct);
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.ConciliacionVenta SET versionConciliador='pendiente',etapaProcesamiento=NULL,
                    intentosProcesamiento=0,fechaInicioProceso=NULL,fechaFinProceso=NULL,
                    identificadorProceso=NULL,fechaBloqueoHasta=NULL,mensajeError=NULL
                WHERE idConciliacionVenta=@Id AND identificadorProceso=@Token;
                """, new { trabajo.Id, Token = token }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var definitivo = trabajo.Intento >= 3 || ex is UnauthorizedAccessException or InvalidDataException;
            _logger.LogWarning("Recepción {Proveedor}, corte {Corte}, archivo {Archivo}, intento {Intento}, etapa {Etapa}: {Tipo}, SQL {Numero}.",
                trabajo.Proveedor, trabajo.Id, trabajo.Archivo, trabajo.Intento, etapa, ex.GetType().Name, (ex.GetBaseException() as SqlException)?.Number);
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.ConciliacionVenta SET idEstadoConciliacion=CASE WHEN @Definitivo=1 THEN 2005 ELSE 2002 END,
                    etapaProcesamiento=CASE WHEN @Definitivo=1 THEN 'ERROR_ARCHIVO' ELSE 'EN_COLA_ARCHIVO' END,
                    mensajeError=CASE WHEN @Definitivo=1 THEN N'No se pudieron guardar los movimientos. El original se conserva. Usa Volver a comparar.' END,
                    fechaFinProceso=SYSUTCDATETIME(),identificadorProceso=NULL,
                    fechaBloqueoHasta=CASE WHEN @Definitivo=1 THEN NULL ELSE DATEADD(SECOND,30,SYSUTCDATETIME()) END
                WHERE idConciliacionVenta=@Id AND identificadorProceso=@Token AND estado=1 AND idEstadoConciliacion=2003;
                """, new { trabajo.Id, Token = token, Definitivo = definitivo }, cancellationToken: ct));
        }
        return true;
    }

    private async Task<AlcanceConciliacion> ObtenerAlcanceTrabajoAsync(int usuario, int pais, string tiendas, bool cruce, CancellationToken ct)
    {
        var requeridas = JsonSerializer.Deserialize<int[]>(tiendas);
        if (requeridas is not { Length: > 0 } || requeridas.Any(id => id <= 0))
            throw new UnauthorizedAccessException();
        var permitidas = await _administracion.GetAsync<int[]>(FormattableString.Invariant(
            $"api/internal/finanzas/conciliacion/alcance?idUsuario={usuario}&idPais={pais}&cruce={cruce}"), ct);
        if (permitidas is null || requeridas.Except(permitidas).Any())
            throw new UnauthorizedAccessException();
        return new(pais, permitidas);
    }

    private async Task CompletarMarcasAsync(DbConnection conexion, DbTransaction tx, int id, int archivo,
        ConciliacionCrudoEntrada entrada, ConciliacionCrudoAnalisisResponse analisis, AlcanceConciliacion alcance,
        ContextoOperacion actor, CancellationToken ct)
    {
        var faltaMarca = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT TOP(1) 1 FROM finanzas.ConciliacionVentaMovimientoExterno
            WHERE idConciliacionVentaArchivo=@Archivo AND tipoRegistro='TRANSACCION' AND marcaTarjeta IS NULL
                AND NOT EXISTS(SELECT 1 FROM finanzas.ConciliacionVentaMovimientoExterno
                    WHERE idConciliacionVentaArchivo=@Archivo AND tipoRegistro='TRANSACCION' AND marcaTarjeta IS NOT NULL);
            """, new { Archivo = archivo }, tx, cancellationToken: ct));
        if (faltaMarca != 1) return;
        var (_, normalizado) = ConciliacionCrudoNormalizador.AnalyzeAndNormalize(analisis.NombreArchivo, entrada.Contenido, ct);
        if (normalizado.Movimientos.Any(movimiento => movimiento.Tipo == "TRANSACCION" && movimiento.Marca is not null))
            await GuardarMovimientosAsync(conexion, tx, id, archivo, alcance, actor, normalizado,
                SerializeMovements(normalizado, ct), true, null, ct);
    }

    private async Task GuardarMovimientosAsync(DbConnection conexion, DbTransaction tx, int id, int archivo,
        AlcanceConciliacion alcance, ContextoOperacion actor, ConciliacionCrudoNormalizado normalizado, string movimientos,
        bool reutilizado, string? token, CancellationToken ct)
    {
        var (filas, _, _) = await EjecutarAsync(conexion, tx, "finanzas.ConciliacionVentasGuardarNormalizado",
            [.. ParametrosAlcance(alcance), P("@IdConciliacion", id), P("@IdArchivo", archivo), P("@Proveedor", normalizado.Proveedor),
                P("@IdUsuario", actor.UsuarioId), P("@VersionNormalizador", normalizado.VersionImportador),
                P("@Movimientos", movimientos), P("@Controles", JsonSerializer.Serialize(normalizado.Controles, Json)),
                P("@MovimientosSinMarca", reutilizado && normalizado.Proveedor == "CREDOMATIC" ? PayloadSinMarca(movimientos) : null),
                .. (token is null ? [] : new[] { P("@ProcesoRecepcion", token) })], ct, tiempoMaximo: 300);
        var fila = filas.Single();
        var cantidad = Convert.ToInt32(fila.GetValueOrDefault("marcasCompletadas"), CultureInfo.InvariantCulture);
        if (cantidad > 0)
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_ARCHIVO",
                Id(archivo), "COMPLETAR_MARCAS", "Marcas recuperadas del mismo original, conservando los importes, parejas y evidencia.",
                new { IdArchivo = archivo, Cantidad = cantidad }, ct);
        if (!Convert.ToBoolean(fila["reutilizado"], CultureInfo.InvariantCulture))
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_ARCHIVO",
                Id(archivo), "NORMALIZAR_CRUDO", "Movimientos externos y evidencia guardados. Cruce con ventas internas pendiente.",
                new { IdConciliacion = id, IdArchivo = archivo, normalizado.VersionImportador,
                    normalizado.Transacciones, normalizado.Lotes, Registros = normalizado.Movimientos.Count }, ct);
    }
}
