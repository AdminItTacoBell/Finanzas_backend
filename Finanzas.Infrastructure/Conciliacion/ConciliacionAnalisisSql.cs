using System.IO.Compression;
using System.Text.Json.Nodes;
using Finanzas.Application.Conciliacion;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    internal const long MaximoExpandidoDiario = 80L * 1024 * 1024;
    internal const long MaximoExpandidoCredomatic = 128L * 1024 * 1024;

    internal static long ValidateContainer(string name, byte[] bytes, bool reconocerCredomatic = false)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is not (".xls" or ".xlsx") || name.Length>255 ||
            bytes.Length is < 4 or > 20*1024*1024)
            throw new InvalidOperationException("Selecciona un archivo .xls o .xlsx de hasta 20 MB.");
        if (extension == ".xls")
        {
            if (!ConciliacionLibroCrudo.EsXls(bytes)) throw new InvalidOperationException("El archivo no es un XLS binario válido.");
            return bytes.LongLength; // HSSF se lee sin ejecutar macros, vínculos ni fórmulas.
        }
        try
        {
            using var stream = new MemoryStream(bytes,false);
            using var zip = new ZipArchive(stream,ZipArchiveMode.Read);
            if (zip.Entries.Count>2000 || zip.GetEntry("[Content_Types].xml") is null || zip.GetEntry("xl/workbook.xml") is null)
                throw new InvalidDataException();
            long size=0;
            foreach (var entry in zip.Entries)
            {
                size=checked(size+entry.Length);
                if (size>(reconocerCredomatic ? MaximoExpandidoCredomatic : MaximoExpandidoDiario) || entry.FullName.Contains("vbaProject",StringComparison.OrdinalIgnoreCase) ||
                    entry.FullName.StartsWith("xl/externalLinks/",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            }
            return size;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException)
        {
            throw new InvalidOperationException("El archivo no es un XLSX permitido, contiene vínculos externos/macros o excede el tamaño descomprimido.",ex);
        }
    }

    public async Task<IReadOnlyList<ConciliacionCrudoAnalisisResponse>> AnalizarAsync(
        IReadOnlyList<ConciliacionCrudoEntrada> archivos, AlcanceConciliacion alcance, CancellationToken ct)
    {
        await ValidarCargaAsync(alcance, ct);
        return AnalyzeFiles(archivos, ct);
    }

    private async Task ValidarCargaAsync(AlcanceConciliacion alcance, CancellationToken ct)
    {
        if (alcance.Permitidos.Length == 0)
            throw new InvalidOperationException("No tienes tiendas autorizadas para esta carga.");
        var referencias = JsonNode.Parse(await ObtenerReferenciasAsync(ct))!;
        if (!referencias["paises"]!.AsArray().Any(pais => pais?["idPais"]?.GetValue<int>() == alcance.IdPais
            && pais["abreviatura"]?.GetValue<string>() == "GT" && pais["estado"]?.GetValue<int>() == 1))
            throw new InvalidOperationException("La carga de estos formatos está habilitada únicamente para Guatemala.");
    }

    private static List<ConciliacionCrudoAnalisisResponse> AnalyzeFiles(IReadOnlyList<ConciliacionCrudoEntrada> files, CancellationToken ct)
    {
        if (files.Count is < 1 or > 2 || files.Sum(f => (long)f.Contenido.Length) > 40L * 1024 * 1024)
            throw new InvalidOperationException("Selecciona el crudo diario de Visa, Credomatic o ambos; máximo dos archivos y 40 MB en total.");
        var analyses = new List<ConciliacionCrudoAnalisisResponse>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var (analysis, normalized) = ConciliacionCrudoNormalizador.AnalyzeAndNormalize(file.NombreArchivo, file.Contenido, ct);
            if (analyses.Any(a => a.Proveedor == analysis.Proveedor))
                throw new InvalidOperationException("Seleccionaste dos archivos del mismo proveedor. Esta carga admite un crudo diario por proveedor.");
            analyses.Add(analysis with { Normalizacion = new(normalized.Valido, normalized.VersionImportador,
                normalized.Transacciones, normalized.Lotes, normalized.BrutoTransacciones, normalized.ComisionLotes,
                normalized.NetoReportado, normalized.ImportesRecuperados,
                normalized.Controles.Where(c => c.Nivel != "OK")
                    .Select(c => new ConciliacionNormalizacionControl(c.Codigo, c.Nivel, c.Mensaje, c.Hoja, c.Fila, c.Esperado, c.Obtenido)).ToArray()),
                Advertencias = analysis.Advertencias.Where(message => !message.StartsWith("Se reconocieron", StringComparison.Ordinal)).ToArray() });
        }
        return analyses;
    }
}
