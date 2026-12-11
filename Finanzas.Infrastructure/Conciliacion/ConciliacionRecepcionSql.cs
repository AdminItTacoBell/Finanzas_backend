using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    public async Task<IReadOnlyList<ConciliacionCargaDirectaResponse>> RecibirAsync(
        IReadOnlyList<ConciliacionCrudoEntrada> archivos, DateTime desde, DateTime hasta, AlcanceConciliacion alcance,
        ContextoOperacion actor, CancellationToken ct)
    {
        if (desde == default || hasta == default || desde.Date > hasta.Date || (hasta.Date - desde.Date).TotalDays > 365)
            throw new InvalidOperationException("Confirma un período de ventas válido, de hasta 366 días.");

        await ValidarCargaAsync(alcance, ct);
        var lotes = archivos.Zip(AnalyzeFiles(archivos, ct), PrepararOriginal)
            .OrderBy(lote => lote.Analisis.Proveedor, StringComparer.Ordinal).ToArray();
        var almacenados = new HashSet<string>(StringComparer.Ordinal);
        var asociados = new HashSet<string>(StringComparer.Ordinal);
        var rutas = new List<(string Ruta, bool Existente)>();
        var confirmando = false;
        var confirmado = false;
        try
        {
            await using var conexion = _conexiones.CreateConnection();
            await conexion.OpenAsync(ct);
            foreach (var lote in lotes)
            {
                var ruta = await conexion.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
                    SELECT rutaArchivo FROM finanzas.ConciliacionVentaArchivo
                    WHERE idPais=@IdPais AND proveedor=@Proveedor AND huellaArchivo=@Huella
                        AND versionImportador='recepcion-1' AND fechaDocumento=@Fecha
                        AND estado=1 AND idEstadoValidacion IN (2100,2102) AND rutaArchivo IS NOT NULL AND rutaArchivo<>'';
                    """, new { alcance.IdPais, lote.Analisis.Proveedor, lote.Fecha, lote.Huella }, cancellationToken: ct));
                if (ruta is not null)
                {
                    rutas.Add((ruta, true));
                    continue;
                }
                ruta = await _originales.SubirAsync(alcance.IdPais, "recepcion", lote.Analisis.NombreArchivo, lote.Archivo.Contenido, ct);
                almacenados.Add(ruta);
                rutas.Add((ruta, false));
            }

            var respuestas = new List<ConciliacionCargaDirectaResponse>();
            await using var tx = await conexion.BeginTransactionAsync(ct);
            for (var i = 0; i < lotes.Length; ++i)
            {
                var lote = lotes[i];
                var (ruta, existente) = rutas[i];
                var (filas, _, _) = await EjecutarAsync(conexion, tx, "finanzas.ConciliacionVentasCargaDirecta",
                    [.. ParametrosAlcance(alcance), P("@Proveedor", lote.Analisis.Proveedor), P("@Desde", desde.Date),
                        P("@Hasta", hasta.Date), P("@IdUsuario", actor.UsuarioId), P("@NombreArchivo", lote.Analisis.NombreArchivo),
                        P("@Huella", lote.Huella), P("@Tamano", lote.Archivo.Contenido.LongLength), P("@FechaDocumento", lote.Fecha),
                        P("@OrigenFecha", lote.Detectada ? "CONTENIDO" : "CONFIRMADA"), P("@Ruta", ruta)], ct);
                var fila = filas.Single();
                var id = Convert.ToInt32(fila["idConciliacion"], CultureInfo.InvariantCulture);
                var archivo = Convert.ToInt32(fila["idArchivo"], CultureInfo.InvariantCulture);
                var reutilizado = Convert.ToBoolean(fila["historicoReutilizado"], CultureInfo.InvariantCulture);
                var archivoReutilizado = Convert.ToBoolean(fila["archivoReutilizado"], CultureInfo.InvariantCulture);
                if (existente && !archivoReutilizado)
                    throw new InvalidOperationException("El original cambió durante la recepción. Vuelve a seleccionar el archivo.");
                if (!archivoReutilizado) asociados.Add(ruta);

                if (!reutilizado)
                {
                    if (await EncolarOriginalAsync(conexion, tx, id, archivo, false, ct) != 1)
                        throw new InvalidOperationException("No se pudo encolar el original.");
                    await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_LOTE",
                        Id(id), "RECIBIR_CRUDO", "Original recibido y en espera del guardado de movimientos.",
                        new { IdConciliacion = id, IdArchivo = archivo, lote.Analisis.Proveedor,
                            Desde = desde.Date, Hasta = hasta.Date, FechaDocumento = lote.Fecha, ArchivoReutilizado = archivoReutilizado }, ct);
                }

                var corte = await ObtenerEnTransaccionAsync(conexion, tx, id, alcance, ct);
                if (reutilizado && corte.IdEstadoConciliacion == 2000
                    && await EncolarOriginalAsync(conexion, tx, id, archivo, true, ct) == 1)
                {
                    await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_LOTE",
                        Id(id), "RECUPERAR_ORIGINAL", "Se reanuda el guardado del original recibido anteriormente.", null, ct);
                    corte = await ObtenerEnTransaccionAsync(conexion, tx, id, alcance, ct);
                }
                if (reutilizado && corte.IdEstadoConciliacion == 2004 && lote.Analisis.Proveedor == "CREDOMATIC")
                    await CompletarMarcasAsync(conexion, tx, id, archivo, lote.Archivo, lote.Analisis, alcance, actor, ct);

                var mensaje = !reutilizado ? "Original recibido. Los movimientos se guardan en el servidor."
                    : corte.IdEstadoConciliacion == 2005 ? "El original está guardado. Usa Volver a comparar para reintentar."
                    : "Este archivo ya tiene un corte para el período y las tiendas seleccionadas.";
                respuestas.Add(new(corte, reutilizado, archivoReutilizado, mensaje));
            }
            confirmando = true;
            await tx.CommitAsync(ct);
            confirmado = true;
            return respuestas;
        }
        finally
        {
            if (!confirmando || confirmado)
                foreach (var ruta in almacenados)
                    if (!confirmado || !asociados.Contains(ruta)) await LimpiarOriginalAsync(ruta);
            if (confirmando && !confirmado)
                _logger.LogWarning("Confirmación incierta en recepción de Conciliación. Se conservaron los originales.");
        }
    }

    public async Task<ConciliacionRecepcionResponse> RecibirEnBorradorAsync(int id, ConciliacionCrudoEntrada archivo,
        AlcanceConciliacion alcance, ContextoOperacion actor, CancellationToken ct)
    {
        var corte = await ObtenerAsync(id, alcance, ct) ?? throw new KeyNotFoundException();
        if (corte.IdEstadoConciliacion != 2000) throw new InvalidOperationException("Solo puedes cargar archivos en un borrador.");
        ValidateContainer(archivo.NombreArchivo, archivo.Contenido);
        var nombre = Path.GetFileName(archivo.NombreArchivo.Replace('\\', '/'));
        var fecha = archivo.FechaDocumento?.Date ?? throw new InvalidOperationException("Confirma la fecha documental.");
        var ruta = await _originales.SubirAsync(alcance.IdPais, Id(id), nombre, archivo.Contenido, ct);
        var confirmando = false;
        var confirmado = false;
        var reutilizado = false;
        try
        {
            await using var conexion = _conexiones.CreateConnection();
            await conexion.OpenAsync(ct);
            await using var tx = await conexion.BeginTransactionAsync(ct);
            var (filas, _, _) = await EjecutarAsync(conexion, tx, Portal,
                [.. ParametrosPortal("ARCHIVO", alcance), P("@IdConciliacion", id), P("@IdUsuario", actor.UsuarioId),
                    P("@NombreArchivo", nombre), P("@Huella", SHA256.HashData(archivo.Contenido)),
                    P("@Tamano", archivo.Contenido.LongLength), P("@FechaDocumento", fecha), P("@Ruta", ruta)], ct);
            var fila = filas.Single();
            var idArchivo = Convert.ToInt32(fila["idArchivo"], CultureInfo.InvariantCulture);
            reutilizado = Convert.ToBoolean(fila["reutilizado"], CultureInfo.InvariantCulture);
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "CONCILIACION", "CONCILIACION_ARCHIVO",
                Id(idArchivo), "RECIBIR_ARCHIVO", "Archivo crudo recibido; pendiente de normalización y conciliación.",
                new { IdConciliacion = id, IdArchivo = idArchivo, Nombre = nombre, FechaDocumento = fecha, Reutilizado = reutilizado }, ct);
            confirmando = true;
            await tx.CommitAsync(ct);
            confirmado = true;
            return new(idArchivo, reutilizado, "RECIBIDO",
                "Archivo recibido. Todavía no se han validado sus importes ni ejecutado la conciliación.");
        }
        finally
        {
            if (!confirmando || (confirmado && reutilizado)) await LimpiarOriginalAsync(ruta);
        }
    }

    private static (ConciliacionCrudoEntrada Archivo, ConciliacionCrudoAnalisisResponse Analisis, DateTime Fecha,
        bool Detectada, byte[] Huella) PrepararOriginal(ConciliacionCrudoEntrada archivo, ConciliacionCrudoAnalisisResponse analisis)
    {
        if (analisis.Normalizacion?.Valido != true)
            throw new InvalidOperationException($"El archivo «{analisis.NombreArchivo}» no supera los controles de importación. " +
                string.Join(" ", analisis.Normalizacion?.Controles.Where(control => control.Nivel == "ERROR").Take(3).Select(control => control.Mensaje) ?? []));

        var detectada = analisis.FechaDocumento is null ? (DateTime?)null
            : DateTime.ParseExact(analisis.FechaDocumento, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (detectada is not null && archivo.FechaDocumento is not null && detectada != archivo.FechaDocumento.Value.Date)
            throw new InvalidOperationException("La fecha confirmada no coincide con la fecha documental del crudo.");
        var fecha = detectada ?? archivo.FechaDocumento?.Date
            ?? throw new InvalidOperationException("Confirma la fecha documental del archivo sin movimientos.");
        if (fecha.Year is < 2000 or >= 2100) throw new InvalidOperationException("La fecha documental debe estar entre 2000 y 2099.");
        return (archivo, analisis, fecha, detectada is not null, Convert.FromHexString(analisis.HuellaArchivo));
    }

    private static Task<int> EncolarOriginalAsync(DbConnection conexion, DbTransaction tx, int id, int archivo,
        bool recuperar, CancellationToken ct) => conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.ConciliacionVenta SET versionConciliador='recepcion-async-1',
                etapaProcesamiento='EN_COLA_ARCHIVO',idEstadoConciliacion=2002,
                parametrosJson=JSON_MODIFY(parametrosJson,'$.archivoRecepcion',@Archivo)
            WHERE idConciliacionVenta=@Id AND idEstadoConciliacion=2000 AND estado=1 AND versionConciliador='pendiente'
                AND (@Recuperar=0 OR EXISTS(
                    SELECT 1 FROM finanzas.ConciliacionVentaArchivo WHERE idConciliacionVentaArchivo=@Archivo
                        AND estado=1 AND idEstadoValidacion=2100 AND rutaArchivo LIKE 's3://%'));
            """, new { Id = id, Archivo = archivo, Recuperar = recuperar }, tx, cancellationToken: ct));

    private async Task LimpiarOriginalAsync(string ruta)
    {
        try
        {
            using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _originales.EliminarAsync(ruta, limite.Token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo limpiar un original sin referencia de Conciliación. Tipo {Tipo}.", ex.GetType().Name);
        }
    }
}
