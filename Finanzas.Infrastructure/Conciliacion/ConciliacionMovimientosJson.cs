using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    // Contrato por ubicación original: conserva duplicados bancarios y resuelve FK, no empareja ventas.
    internal static string SerializeMovements(ConciliacionCrudoNormalizado normalized, CancellationToken ct = default)
    {
        if (!normalized.Valido) throw new InvalidOperationException("No se pueden persistir movimientos con errores de importacion.");
        var locations = new HashSet<(string, int, int)>();
        var warnings = normalized.Controles.Where(c => c.Nivel == "ADVERTENCIA" && c.Hoja is not null && c.Fila.HasValue)
            .GroupBy(c => (c.Hoja!, c.Fila!.Value))
            .ToDictionary(group => group.Key, group => string.Join(", ", group.Select(c => c.Codigo).Distinct()));
        var payload = normalized.Movimientos.Select((m, index) =>
        {
            if (index % 128 == 0) ct.ThrowIfCancellationRequested();
            if (m.Fila < 1 || m.Subregistro is < 0 or > 255 || !locations.Add((m.Hoja, m.Fila, m.Subregistro)))
                throw new InvalidOperationException("Ubicacion de movimiento duplicada o invalida.");
            if (m.Padre is { } parent && (parent < 0 || parent >= normalized.Movimientos.Count || parent == index))
                throw new InvalidOperationException("Relacion de lote invalida.");
            var observation = warnings.GetValueOrDefault((m.Hoja, m.Fila));
            return new
            {
                indice = index, padre = m.Padre,
                nombreHoja = CheckLength(m.Hoja, "nombreHoja", 128),
                numeroFila = m.Fila,
                numeroSubregistro = m.Subregistro,
                tipoRegistro = CheckLength(m.Tipo, "tipoRegistro", 24),
                origenRegistro = CheckLength(m.Origen == "CRUDO" ? "FILA_ORIGEN" : m.Origen, "origenRegistro", 24),
                fechaPagoReportada = m.FechaPago,
                fechaCierre = m.FechaCierre,
                fechaVenta = m.FechaVenta,
                fechaDescuento = m.FechaDescuento,
                fechaTransaccionDescuento = m.FechaTransaccionDescuento,
                horaVenta = m.HoraVenta?.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
                afiliacionOriginal = CheckLength(m.AfiliacionOriginal, "afiliacionOriginal", 100),
                afiliacionNormalizada = CheckLength(m.AfiliacionNormalizada, "afiliacionNormalizada", 100),
                autorizacionOriginal = CheckLength(m.AutorizacionOriginal, "autorizacionOriginal", 100),
                autorizacionNormalizada = CheckLength(m.AutorizacionNormalizada, "autorizacionNormalizada", 100),
                referenciaOriginal = CheckLength(m.Referencia, "referenciaOriginal", 100),
                numeroTerminal = CheckLength(m.Terminal, "numeroTerminal", 100),
                numeroLoteBanco = CheckLength(m.Lote, "numeroLoteBanco", 100),
                numeroDocumento = CheckLength(m.Documento, "numeroDocumento", 100),
                numeroLiquidacion = CheckLength(m.Liquidacion, "numeroLiquidacion", 50),
                codigoComercio = CheckLength(m.Comercio, "codigoComercio", 50),
                numeroCierre = CheckLength(m.Cierre, "numeroCierre", 50),
                nombreComercio = CheckLength(m.NombreComercio, "nombreComercio", 200),
                cantidadTransaccionesReportada = m.CantidadReportada,
                ultimosCuatroTarjeta = CheckLength(m.UltimosCuatro, "ultimosCuatroTarjeta", 4),
                marcaTarjeta = CheckLength(m.Marca, "marcaTarjeta", 30),
                tipoTransaccion = CheckLength(m.TipoTransaccion, "tipoTransaccion", 50),
                montoBruto = m.Bruto,
                montoImpuestoTurismo = m.Turismo,
                montoPropina = m.Propina,
                montoIvaVenta = m.IvaVenta,
                montoComision = m.Comision,
                montoIvaComision = m.IvaComision,
                montoRetencion = m.Retencion,
                montoNeto = m.Neto,
                montoDescuento = m.Descuento,
                descripcion = CheckLength(m.Descripcion, "descripcion", 500),
                razon = CheckLength(m.Razon, "razon", 500),
                codigoRestauranteOrigen = CheckLength(m.CodigoRestaurante, "codigoRestauranteOrigen", 20),
                rolAfiliacion = CheckLength(m.RolAfiliacion, "rolAfiliacion", 20),
                idEstadoValidacion = m.Evidencia.Count > 0 || observation is not null ? 2201 : 2200,
                observaciones = CheckLength(observation, "observaciones", 1000),
                evidenciaImportacionJson = m.Evidencia.Count == 0 ? null : JsonSerializer.Serialize(m.Evidencia, Json),
            };
        });
        // Validar y serializar cada fila al recorrerla, antes de guardar el original.
        return JsonSerializer.Serialize(payload, Json);
    }

    private static string? CheckLength(string? value, string name, int length)
    {
        if (value?.Length > length)
            throw new InvalidOperationException($"El campo {name} supera {length} caracteres; no se guardara truncado.");
        return value;
    }

    internal static string PayloadSinMarca(string payload)
    {
        var rows=JsonNode.Parse(payload)!.AsArray();
        foreach(var row in rows)row!["marcaTarjeta"]=null;
        return rows.ToJsonString(Json);
    }
}

