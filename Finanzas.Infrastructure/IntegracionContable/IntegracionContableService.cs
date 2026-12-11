using Finanzas.Application.Catalogos;
using Finanzas.Application.IntegracionContable;
using Finanzas.Domain.IntegracionContable;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography;

namespace Finanzas.Infrastructure.IntegracionContable;

internal sealed class IntegracionContableService : IIntegracionContableService
{
    private const string OrigenDefault = "PEYA";
    private const int EstadoCargado = 1;
    private const int EstadoValidado = 2;
    private const int EstadoEnviado = 3;
    private const int EstadoErrorValidacion = 4;
    private const int EstadoErrorEnvio = 5;

    private readonly IntegracionContableDbContext _dbContext;
    private readonly IntegracionGpApiClient _integracionGpApiClient;
    private readonly AuditoriaIntegracionContable _auditoria;

    public IntegracionContableService(
        IntegracionContableDbContext dbContext,
        IntegracionGpApiClient integracionGpApiClient,
        AuditoriaIntegracionContable auditoria)
    {
        _dbContext = dbContext;
        _integracionGpApiClient = integracionGpApiClient;
        _auditoria = auditoria;
    }

    public async Task<CatalogoPagina<IntegracionContableLoteResponse>> GetPageAsync(
        int page,
        int pageSize,
        DateTime? fechaInicio = null,
        DateTime? fechaFin = null,
        int? estadoIntegracion = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedPageSize = pageSize switch
        {
            < 1 => 10,
            > 100 => 100,
            _ => pageSize
        };

        var normalizedSearchTerm = string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim();
        var normalizedFechaInicio = fechaInicio?.Date;
        var normalizedFechaFin = fechaFin?.Date;

        var query = _dbContext.IntegracionesContablesLote
            .AsNoTracking()
            .Where(x => x.Estado == 1);

        if (normalizedFechaInicio.HasValue)
        {
            query = query.Where(x => x.FechaTransaccion >= normalizedFechaInicio.Value);
        }

        if (normalizedFechaFin.HasValue)
        {
            query = query.Where(x => x.FechaTransaccion <= normalizedFechaFin.Value);
        }

        if (estadoIntegracion.HasValue && estadoIntegracion.Value > 0)
        {
            query = query.Where(x => x.EstadoIntegracion == estadoIntegracion.Value);
        }

        if (!string.IsNullOrWhiteSpace(normalizedSearchTerm))
        {
            query = query.Where(x =>
                EF.Functions.Like(x.NumeroLote, $"%{normalizedSearchTerm}%") ||
                EF.Functions.Like(x.Referencia, $"%{normalizedSearchTerm}%") ||
                EF.Functions.Like(x.NombreArchivo, $"%{normalizedSearchTerm}%") ||
                EF.Functions.Like(x.OrigenIntegracion, $"%{normalizedSearchTerm}%"));
        }

        query = query
            .OrderByDescending(x => x.FechaCreado)
            .ThenByDescending(x => x.IdIntegracionContableLote);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .Select(x => MapSummary(x))
            .ToListAsync(cancellationToken);

        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)normalizedPageSize);

        return new CatalogoPagina<IntegracionContableLoteResponse>(
            items,
            normalizedPage,
            normalizedPageSize,
            totalCount,
            totalPages);
    }

    public async Task<IntegracionContableLoteDetalleResponse?> GetByIdAsync(
        int idIntegracionContableLote,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.IntegracionesContablesLote
            .AsNoTracking()
            .Include(x => x.Lineas)
            .FirstOrDefaultAsync(x => x.IdIntegracionContableLote == idIntegracionContableLote && x.Estado == 1, cancellationToken);

        return entity is null ? null : MapDetail(entity);
    }

    public async Task<IntegracionContableLoteDetalleResponse> CreateAsync(
        IntegracionContableLoteCreateRequest request,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        ValidateCreateRequest(request);

        var origenIntegracion = string.IsNullOrWhiteSpace(request.OrigenIntegracion)
            ? OrigenDefault
            : request.OrigenIntegracion.Trim().ToUpperInvariant();

        await EnsureUniqueAsync(request.NumeroLote.Trim(), origenIntegracion, cancellationToken);

        var parsedWorkbook = IntegracionContableExcelParser.Parse(request.ArchivoContenido);
        var mensajeCarga = "Archivo cargado correctamente.";

        if (parsedWorkbook.PrecisionIssues.Count > 0)
        {
            var diff = parsedWorkbook.TotalDebito - parsedWorkbook.TotalCredito;
            var absDiff = Math.Abs(diff);
            if (absDiff <= 1.00m)
            {
                parsedWorkbook = AplicarAjusteRedondeo(parsedWorkbook, diff, absDiff);
                if (absDiff > 0m)
                {
                    mensajeCarga = $"Archivo cargado. Ajuste de redondeo de Q {absDiff:N2} aplicado en la ultima linea para cuadrar debito y credito.";
                }
            }
        }

        var storedFilePath = await SaveFileAsync(request.NombreArchivo, request.ArchivoContenido, cancellationToken);
        var utcNow = DateTime.UtcNow;

        var lote = new IntegracionContableLote
        {
            NumeroLote = request.NumeroLote.Trim(),
            OrigenIntegracion = origenIntegracion,
            FechaTransaccion = parsedWorkbook.FechaTransaccion,
            Referencia = parsedWorkbook.Referencia,
            NombreArchivo = request.NombreArchivo.Trim(),
            RutaArchivo = storedFilePath,
            TotalLineas = parsedWorkbook.TotalLineas,
            TotalDebito = parsedWorkbook.TotalDebito,
            TotalCredito = parsedWorkbook.TotalCredito,
            EstadoIntegracion = EstadoCargado,
            IntentosEnvios = 0,
            CodigoResultado = null,
            MensajeResultado = mensajeCarga,
            CreadoPor = userId,
            FechaCreado = utcNow,
            Estado = 1,
            Lineas = parsedWorkbook.Lineas
                .Select(linea => new IntegracionContableLoteLinea
                {
                    OrdenLinea = linea.OrdenLinea,
                    NumeroCuenta = linea.NumeroCuenta,
                    Descripcion = linea.Descripcion,
                    MontoDebito = linea.MontoDebito,
                    MontoCredito = linea.MontoCredito,
                    Estado = 1,
                    CreadoPor = userId,
                    FechaCreado = utcNow,
                })
                .ToList(),
        };

        await using var transaccion = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        _dbContext.IntegracionesContablesLote.Add(lote);
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new InvalidOperationException("Ya existe un lote registrado con ese número y origen de integración.", ex);
        }
        await using var bloqueo = await BloqueoLoteContable.AdquirirAsync(_dbContext.Database, lote.IdIntegracionContableLote, cancellationToken);

        _auditoria.Registrar(
            "INTEGRACION_CONTABLE",
            "LOTE_CONTABLE",
            lote.IdIntegracionContableLote.ToString(),
            "LOTE_CREADO",
            userId,
            "Lote contable cargado para validacion y envio a Dynamics GP.",
            estadoNuevo: AuditSnapshot(lote),
            detalle: new { ArchivoSha256 = ComputeSha256(request.ArchivoContenido) });
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaccion.CommitAsync(cancellationToken);

        try
        {
            ValidateParsedWorkbook(parsedWorkbook);

            lote.EstadoIntegracion = EstadoValidado;
            lote.CodigoResultado = "VALIDADO";
            lote.MensajeResultado = "El lote fue validado correctamente y esta listo para enviarse a GP.";
            lote.ModificadoPor = userId;
            lote.FechaModificado = DateTime.UtcNow;
            _auditoria.Registrar(
                "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
                "VALIDACION_EXITOSA", userId, "El lote contable supero la validacion.",
                estadoNuevo: AuditSnapshot(lote));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            await MarkErrorAsync(
                lote,
                EstadoErrorValidacion,
                "VALIDACION",
                exception.Message,
                exception.Message,
                userId,
                cancellationToken);

            return MapDetail(lote);
        }

        await SendToGpAsync(lote, userId, cancellationToken);

        return MapDetail(lote);
    }

    public async Task<IntegracionContableLoteDetalleResponse> ReenviarAsync(
        int idIntegracionContableLote,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        await using var bloqueo = await BloqueoLoteContable.AdquirirAsync(_dbContext.Database, idIntegracionContableLote, cancellationToken);
        var lote = await _dbContext.IntegracionesContablesLote
            .Include(x => x.Lineas)
            .FirstOrDefaultAsync(x => x.IdIntegracionContableLote == idIntegracionContableLote && x.Estado == 1, cancellationToken);

        if (lote is null)
        {
            throw new KeyNotFoundException("El lote de integracion contable no existe.");
        }

        if (lote.EstadoIntegracion == EstadoEnviado)
        {
            throw new InvalidOperationException("El lote ya fue enviado correctamente a GP.");
        }

        if (lote.EstadoIntegracion == EstadoErrorValidacion)
        {
            throw new InvalidOperationException("El lote tiene errores de validacion y no puede reenviarse a GP.");
        }

        if (lote.EstadoIntegracion is not (EstadoValidado or EstadoErrorEnvio))
        {
            throw new InvalidOperationException("Solo los lotes validados o con error de envio pueden reenviarse a GP.");
        }

        var estadoAnterior = AuditSnapshot(lote);
        lote.EstadoIntegracion = EstadoValidado;
        lote.CodigoResultado = "VALIDADO";
        lote.MensajeResultado = "El lote fue validado correctamente y esta listo para enviarse a GP.";
        lote.DetalleError = null;
        lote.ModificadoPor = userId;
        lote.FechaModificado = DateTime.UtcNow;
        _auditoria.Registrar(
            "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
            "REENVIO_SOLICITADO", userId, "Se solicito reenviar el lote contable a Dynamics GP.",
            estadoAnterior, AuditSnapshot(lote));
        await _dbContext.SaveChangesAsync(cancellationToken);

        await SendToGpAsync(lote, userId, cancellationToken);
        return MapDetail(lote);
    }

    public async Task<IntegracionContableLoteDetalleResponse> ReemplazarExcelAsync(
        int idIntegracionContableLote,
        string nombreArchivo,
        byte[] archivoContenido,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        await using var bloqueo = await BloqueoLoteContable.AdquirirAsync(_dbContext.Database, idIntegracionContableLote, cancellationToken);
        var lote = await _dbContext.IntegracionesContablesLote
            .Include(x => x.Lineas)
            .FirstOrDefaultAsync(x => x.IdIntegracionContableLote == idIntegracionContableLote && x.Estado == 1, cancellationToken);

        if (lote is null)
            throw new KeyNotFoundException("El lote de integracion contable no existe.");

        if (lote.EstadoIntegracion == EstadoEnviado)
            throw new InvalidOperationException("El lote ya fue enviado correctamente a GP y no puede modificarse.");

        if (lote.EstadoIntegracion is not (EstadoErrorValidacion or EstadoErrorEnvio))
            throw new InvalidOperationException("Solo los lotes con error de validacion o error de envio permiten reemplazar el archivo.");

        if (string.IsNullOrWhiteSpace(nombreArchivo) || !nombreArchivo.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La plantilla debe subirse en formato .xlsx.");

        if (archivoContenido.Length == 0)
            throw new InvalidOperationException("El archivo no contiene informacion para procesar.");

        var estadoAnterior = AuditSnapshot(lote);
        var parsedWorkbook = IntegracionContableExcelParser.Parse(archivoContenido);
        var mensajeCarga = "Archivo reemplazado correctamente.";

        if (parsedWorkbook.PrecisionIssues.Count > 0)
        {
            var diff = parsedWorkbook.TotalDebito - parsedWorkbook.TotalCredito;
            var absDiff = Math.Abs(diff);
            if (absDiff <= 1.00m)
            {
                parsedWorkbook = AplicarAjusteRedondeo(parsedWorkbook, diff, absDiff);
                if (absDiff > 0m)
                    mensajeCarga = $"Archivo reemplazado. Ajuste de redondeo de Q {absDiff:N2} aplicado en la ultima linea para cuadrar debito y credito.";
            }
        }

        var storedFilePath = await SaveFileAsync(nombreArchivo, archivoContenido, cancellationToken);
        var utcNow = DateTime.UtcNow;

        var oldLineas = lote.Lineas.ToList();
        _dbContext.RemoveRange(oldLineas);

        var newLineas = parsedWorkbook.Lineas.Select(linea => new IntegracionContableLoteLinea
        {
            OrdenLinea = linea.OrdenLinea,
            NumeroCuenta = linea.NumeroCuenta,
            Descripcion = linea.Descripcion,
            MontoDebito = linea.MontoDebito,
            MontoCredito = linea.MontoCredito,
            Estado = 1,
            CreadoPor = userId,
            FechaCreado = utcNow,
        }).ToList();

        lote.NombreArchivo = nombreArchivo.Trim();
        lote.RutaArchivo = storedFilePath;
        lote.FechaTransaccion = parsedWorkbook.FechaTransaccion;
        lote.Referencia = parsedWorkbook.Referencia;
        lote.TotalLineas = parsedWorkbook.TotalLineas;
        lote.TotalDebito = parsedWorkbook.TotalDebito;
        lote.TotalCredito = parsedWorkbook.TotalCredito;
        lote.EstadoIntegracion = EstadoCargado;
        lote.CodigoResultado = null;
        lote.MensajeResultado = mensajeCarga;
        lote.DetalleError = null;
        lote.RequestSoap = null;
        lote.ResponseSoap = null;
        lote.CorrelationId = null;
        lote.FechaEnvio = null;
        lote.FechaRespuesta = null;
        lote.Lineas = newLineas;
        lote.ModificadoPor = userId;
        lote.FechaModificado = utcNow;

        _auditoria.Registrar(
            "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
            "ARCHIVO_REEMPLAZADO", userId, "Se reemplazo el archivo del lote contable.",
            estadoAnterior, AuditSnapshot(lote),
            new { ArchivoSha256 = ComputeSha256(archivoContenido) });

        await _dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            ValidateParsedWorkbook(parsedWorkbook);
            lote.EstadoIntegracion = EstadoValidado;
            lote.CodigoResultado = "VALIDADO";
            lote.MensajeResultado = "El lote fue validado correctamente y esta listo para enviarse a GP.";
            lote.ModificadoPor = userId;
            lote.FechaModificado = DateTime.UtcNow;
            _auditoria.Registrar(
                "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
                "VALIDACION_EXITOSA", userId, "El archivo reemplazado supero la validacion contable.",
                estadoNuevo: AuditSnapshot(lote));
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            await MarkErrorAsync(lote, EstadoErrorValidacion, "VALIDACION", exception.Message, exception.Message, userId, cancellationToken);
            return MapDetail(lote);
        }

        await SendToGpAsync(lote, userId, cancellationToken);
        return MapDetail(lote);
    }

    public async Task<IntegracionContableLoteDetalleResponse> InhabilitarAsync(
        int idIntegracionContableLote,
        IntegracionContableInhabilitarRequest request,
        int? userId,
        CancellationToken cancellationToken = default)
    {
        await using var bloqueo = await BloqueoLoteContable.AdquirirAsync(_dbContext.Database, idIntegracionContableLote, cancellationToken);
        var motivo = request.Motivo?.Trim();
        if (string.IsNullOrWhiteSpace(motivo))
        {
            throw new InvalidOperationException("Debes indicar el motivo para inhabilitar la carga contable.");
        }

        if (motivo.Length > 500)
        {
            throw new InvalidOperationException("El motivo no puede exceder 500 caracteres.");
        }

        var lote = await _dbContext.IntegracionesContablesLote
            .Include(x => x.Lineas)
            .FirstOrDefaultAsync(
                x => x.IdIntegracionContableLote == idIntegracionContableLote && x.Estado == 1,
                cancellationToken);

        if (lote is null)
        {
            throw new KeyNotFoundException("La carga contable no existe o ya fue inhabilitada.");
        }

        if (lote.IntentosEnvios > 0 && !request.ConfirmacionGp)
        {
            throw new InvalidOperationException("Confirma que el lote ya fue eliminado, revertido o verificado como inexistente en GP.");
        }

        var estadoAnterior = AuditSnapshot(lote);
        lote.Estado = 0;
        lote.ModificadoPor = userId;
        lote.FechaModificado = DateTime.UtcNow;

        _auditoria.Registrar(
            "INTEGRACION_CONTABLE",
            "LOTE_CONTABLE",
            lote.IdIntegracionContableLote.ToString(),
            "LOTE_INHABILITADO",
            userId,
            "Se inhabilito la carga contable en BellConnect.",
            estadoAnterior,
            AuditSnapshot(lote),
            new
            {
                Motivo = motivo,
                request.ConfirmacionGp,
                FueEnviadoAGp = lote.EstadoIntegracion == EstadoEnviado,
                TuvoIntentosEnvio = lote.IntentosEnvios > 0,
            });

        await _dbContext.SaveChangesAsync(cancellationToken);
        return MapDetail(lote);
    }

    private async Task EnsureUniqueAsync(string numeroLote, string origenIntegracion, CancellationToken cancellationToken)
    {
        var exists = await _dbContext.IntegracionesContablesLote.AnyAsync(
            x => x.NumeroLote == numeroLote && x.OrigenIntegracion == origenIntegracion,
            cancellationToken);

        if (exists)
        {
            throw new InvalidOperationException("Ya existe un lote registrado con ese numero y origen de integracion.");
        }
    }

    private static void ValidateCreateRequest(IntegracionContableLoteCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.NumeroLote))
        {
            throw new InvalidOperationException("El numero de lote es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(request.NombreArchivo))
        {
            throw new InvalidOperationException("El archivo de la plantilla es obligatorio.");
        }

        if (!request.NombreArchivo.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("La plantilla debe subirse en formato .xlsx.");
        }

        if (request.ArchivoContenido.Length == 0)
        {
            throw new InvalidOperationException("El archivo no contiene informacion para procesar.");
        }
    }

    private static IntegracionContableParsedWorkbook AplicarAjusteRedondeo(
        IntegracionContableParsedWorkbook workbook,
        decimal diff,
        decimal absDiff)
    {
        var lineas = workbook.Lineas.ToList();
        var ultima = lineas[^1];

        lineas[^1] = diff > 0m
            ? ultima with { MontoCredito = decimal.Round(ultima.MontoCredito + absDiff, 2) }
            : ultima with { MontoDebito  = decimal.Round(ultima.MontoDebito  + absDiff, 2) };

        return new IntegracionContableParsedWorkbook(
            workbook.FechaTransaccion,
            workbook.Referencia,
            lineas,
            []);
    }

    private static void ValidateParsedWorkbook(IntegracionContableParsedWorkbook workbook)
    {
        if (workbook.Lineas.Count == 0)
        {
            throw new InvalidOperationException("La plantilla no contiene lineas contables.");
        }

        if (workbook.Lineas.Any(x => string.IsNullOrWhiteSpace(x.NumeroCuenta)))
        {
            throw new InvalidOperationException("Todas las lineas deben incluir numero de cuenta.");
        }

        if (workbook.Lineas.Any(x => x.MontoDebito < 0 || x.MontoCredito < 0))
        {
            throw new InvalidOperationException("Los montos de debito y credito no pueden ser negativos en la plantilla.");
        }

        if (workbook.Lineas.Any(x => x.MontoDebito == 0m && x.MontoCredito == 0m))
        {
            throw new InvalidOperationException("Cada linea debe contener debito o credito mayor a cero.");
        }

        if (workbook.TotalDebito <= 0m && workbook.TotalCredito <= 0m)
        {
            throw new InvalidOperationException("La plantilla no contiene montos contables validos.");
        }

        var diferencia = workbook.TotalDebito - workbook.TotalCredito;

        if (workbook.PrecisionIssues.Count > 0)
        {
            var sample = string.Join(", ", workbook.PrecisionIssues
                .Take(10)
                .Select(issue => $"fila {issue.NumeroFila} ({issue.Columna}: {issue.ValorOriginal})"));
            var remaining = workbook.PrecisionIssues.Count > 10
                ? $" y {workbook.PrecisionIssues.Count - 10} fila(s) mas"
                : string.Empty;

            throw new InvalidOperationException(
                $"El archivo contiene {workbook.PrecisionIssues.Count} importe(s) con mas de dos decimales: {sample}{remaining}. " +
                $"Al contabilizar cada linea a dos decimales, debito = Q {workbook.TotalDebito:N2}, credito = Q {workbook.TotalCredito:N2} y la diferencia es Q {Math.Abs(diferencia):N2}. " +
                "Corrige los importes del Excel a dos decimales y agrega una linea de ajuste explicita si corresponde. El sistema no aproxima ni ajusta montos automaticamente.");
        }

        if (diferencia != 0m)
        {
            throw new InvalidOperationException(
                $"El lote no balancea debito y credito. Debito = Q {workbook.TotalDebito:N2}, credito = Q {workbook.TotalCredito:N2}, diferencia = Q {Math.Abs(diferencia):N2}. " +
                "Corrige el Excel con una linea de ajuste explicita; el sistema no aproxima ni modifica importes.");
        }
    }

    private async Task<string> SaveFileAsync(string fileName, byte[] content, CancellationToken cancellationToken)
    {
        var uploadsRoot = Path.Combine(AppContext.BaseDirectory, "uploads", "integracion-contable", DateTime.UtcNow.ToString("yyyyMM"));
        Directory.CreateDirectory(uploadsRoot);

        var safeName = SanitizeFileName(Path.GetFileName(fileName));
        var targetName = $"{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}_{safeName}";
        var physicalPath = Path.Combine(uploadsRoot, targetName);

        await File.WriteAllBytesAsync(physicalPath, content, cancellationToken);
        return physicalPath;
    }

    private static string SanitizeFileName(string fileName)
    {
        foreach (var invalidChar in Path.GetInvalidFileNameChars())
        {
            fileName = fileName.Replace(invalidChar, '_');
        }

        return fileName;
    }

    private async Task MarkErrorAsync(
        IntegracionContableLote lote,
        int estadoIntegracion,
        string codigoResultado,
        string mensajeResultado,
        string detalleError,
        int? userId,
        CancellationToken cancellationToken)
    {
        lote.EstadoIntegracion = estadoIntegracion;
        lote.CodigoResultado = codigoResultado;
        lote.MensajeResultado = mensajeResultado;
        lote.DetalleError = detalleError;
        lote.FechaRespuesta ??= DateTime.UtcNow;
        lote.ModificadoPor = userId;
        lote.FechaModificado = DateTime.UtcNow;

        _auditoria.Registrar(
            "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
            codigoResultado == "VALIDACION" ? "VALIDACION_FALLIDA" : "ENVIO_FALLIDO",
            userId, mensajeResultado,
            estadoNuevo: AuditSnapshot(lote),
            detalle: new { CodigoResultado = codigoResultado, Detalle = detalleError });

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task SendToGpAsync(
        IntegracionContableLote lote,
        int? userId,
        CancellationToken cancellationToken)
    {
        var gpRequest = new IntegracionGpCrearMovimientoRequest(
            lote.NumeroLote,
            DateOnly.FromDateTime(lote.FechaTransaccion),
            lote.Referencia,
            lote.OrigenIntegracion,
            lote.Lineas
                .OrderBy(x => x.OrdenLinea)
                .Select(linea => new IntegracionGpMovimientoLineaRequest(
                    linea.NumeroCuenta,
                    linea.MontoDebito,
                    linea.MontoCredito,
                    linea.Descripcion))
                .ToList());

        try
        {
            lote.IntentosEnvios += 1;
            lote.FechaEnvio = DateTime.UtcNow;
            lote.FechaRespuesta = null;
            lote.CorrelationId = null;
            lote.CodigoResultado = "ENVIANDO";
            lote.MensajeResultado = "Enviando lote hacia GP...";
            lote.DetalleError = null;
            lote.RequestSoap = null;
            lote.ResponseSoap = null;
            lote.ModificadoPor = userId;
            lote.FechaModificado = DateTime.UtcNow;
            _auditoria.Registrar(
                "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
                "ENVIO_INICIADO", userId, "Inicio el envio del lote contable a Dynamics GP.",
                estadoNuevo: AuditSnapshot(lote),
                detalle: new { lote.IntentosEnvios });
            await _dbContext.SaveChangesAsync(cancellationToken);

            var preview = await _integracionGpApiClient.PreviewSoapAsync(gpRequest, cancellationToken);
            lote.RequestSoap = preview.SoapEnvelope;
            lote.ModificadoPor = userId;
            lote.FechaModificado = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            var response = await _integracionGpApiClient.EnviarMovimientoAsync(gpRequest, cancellationToken);
            lote.CorrelationId = response.CorrelationId;
            lote.ResponseSoap = response.RespuestaCruda;
            lote.FechaRespuesta = response.FechaProcesamientoUtc;
            lote.EstadoIntegracion = response.Exitoso ? EstadoEnviado : EstadoErrorEnvio;
            lote.CodigoResultado = response.CodigoResultado;
            lote.MensajeResultado = response.Mensaje;
            lote.DetalleError = response.Exitoso
                ? null
                : !string.IsNullOrWhiteSpace(response.DetalleResultado)
                    ? response.DetalleResultado
                    : response.RespuestaCruda;
            lote.ModificadoPor = userId;
            lote.FechaModificado = DateTime.UtcNow;

            _auditoria.Registrar(
                "INTEGRACION_CONTABLE", "LOTE_CONTABLE", lote.IdIntegracionContableLote.ToString(),
                response.Exitoso ? "ENVIO_EXITOSO" : "ENVIO_FALLIDO",
                userId,
                response.Exitoso ? "El lote contable fue enviado correctamente a Dynamics GP." : "Dynamics GP rechazo el lote contable.",
                estadoNuevo: AuditSnapshot(lote),
                detalle: new { response.CorrelationId, response.CodigoResultado, lote.IntentosEnvios });

            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            var statusCode = (int?)exception.StatusCode;
            var code = statusCode.HasValue ? $"HTTP_{statusCode.Value}" : "ERROR_ENVIO";

            await MarkErrorAsync(
                lote,
                EstadoErrorEnvio,
                code,
                "No se pudo completar el envio a GP.",
                exception.Message,
                userId,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            await MarkErrorAsync(
                lote,
                EstadoErrorEnvio,
                "ERROR_ENVIO",
                "Ocurrio un error al enviar el lote hacia GP.",
                exception.Message,
                userId,
                CancellationToken.None);
        }
    }

    private static IntegracionContableLoteResponse MapSummary(IntegracionContableLote entity) =>
        new(
            entity.IdIntegracionContableLote,
            entity.NumeroLote,
            entity.OrigenIntegracion,
            entity.FechaTransaccion,
            entity.Referencia,
            entity.NombreArchivo,
            entity.RutaArchivo,
            entity.TotalLineas,
            entity.TotalDebito,
            entity.TotalCredito,
            entity.EstadoIntegracion,
            entity.CorrelationId,
            entity.CodigoResultado,
            entity.MensajeResultado,
            entity.FechaEnvio,
            entity.FechaRespuesta,
            entity.IntentosEnvios,
            entity.Estado);

    private static IntegracionContableLoteDetalleResponse MapDetail(IntegracionContableLote entity) =>
        new(
            entity.IdIntegracionContableLote,
            entity.NumeroLote,
            entity.OrigenIntegracion,
            entity.FechaTransaccion,
            entity.Referencia,
            entity.NombreArchivo,
            entity.RutaArchivo,
            entity.TotalLineas,
            entity.TotalDebito,
            entity.TotalCredito,
            entity.EstadoIntegracion,
            entity.CorrelationId,
            entity.CodigoResultado,
            entity.MensajeResultado,
            entity.DetalleError,
            entity.RequestSoap,
            entity.ResponseSoap,
            entity.FechaEnvio,
            entity.FechaRespuesta,
            entity.IntentosEnvios,
            entity.Estado,
            entity.Lineas
                .OrderBy(x => x.OrdenLinea)
                .Select(linea => new IntegracionContableLoteLineaResponse(
                    linea.IdIntegracionContableLoteLinea,
                    linea.OrdenLinea,
                    linea.NumeroCuenta,
                    linea.Descripcion,
                    linea.MontoDebito,
                    linea.MontoCredito))
                .ToList());

    private static object AuditSnapshot(IntegracionContableLote lote) => new
    {
        lote.NumeroLote,
        lote.OrigenIntegracion,
        lote.FechaTransaccion,
        lote.Referencia,
        lote.NombreArchivo,
        lote.TotalLineas,
        lote.TotalDebito,
        lote.TotalCredito,
        lote.EstadoIntegracion,
        lote.IntentosEnvios,
        lote.CodigoResultado,
        lote.MensajeResultado,
        lote.CorrelationId,
        lote.FechaEnvio,
        lote.FechaRespuesta,
        lote.Estado,
    };

    private static string ComputeSha256(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content));

}
