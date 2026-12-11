namespace Finanzas.Infrastructure.Conciliacion;

// Modelo de trabajo del importador. Se corresponde con MovimientoExterno; no crea tablas.
internal sealed class ConciliacionMovimientoCrudo
{
    public required string Hoja { get; init; }
    public required int Fila { get; init; }
    public int Subregistro { get; init; }
    public required string Tipo { get; init; }
    public string Origen { get; init; } = "CRUDO";
    public int? Padre { get; set; } // Indice local, resuelto a FK dentro de la transaccion de persistencia.
    public DateTime? FechaPago { get; init; }
    public DateTime? FechaCierre { get; init; }
    public DateTime? FechaVenta { get; init; }
    public DateTime? FechaDescuento { get; init; }
    public DateTime? FechaTransaccionDescuento { get; init; }
    public TimeSpan? HoraVenta { get; init; }
    public string? AfiliacionOriginal { get; init; }
    public string? AfiliacionNormalizada { get; init; }
    public string? AutorizacionOriginal { get; init; }
    public string? AutorizacionNormalizada { get; init; }
    public string? Referencia { get; init; }
    public string? Terminal { get; init; }
    public string? Lote { get; init; }
    public string? Liquidacion { get; init; }
    public string? Cierre { get; init; }
    public string? Documento { get; init; }
    public string? Comercio { get; init; }
    public string? NombreComercio { get; init; }
    public string? CodigoRestaurante { get; init; }
    public string? RolAfiliacion { get; init; }
    public string? UltimosCuatro { get; init; }
    public string? Marca { get; init; }
    public string? TipoTransaccion { get; init; }
    public int? CantidadReportada { get; set; }
    public decimal? Bruto { get; init; }
    public decimal? Comision { get; init; }
    public decimal? IvaComision { get; init; }
    public decimal? Retencion { get; init; }
    public decimal? Neto { get; init; }
    public decimal? IvaVenta { get; init; }
    public decimal? Turismo { get; init; }
    public decimal? Propina { get; init; }
    public decimal? Descuento { get; init; }
    public string? Descripcion { get; init; }
    public string? Razon { get; init; }
    public List<ConciliacionEvidenciaImporte> Evidencia { get; } = [];
}

internal sealed record ConciliacionEvidenciaImporte(string Hoja, int Fila, string Columna,
    string Campo, string TipoCelda, string ValorOriginal, string Formato, decimal ValorInterpretado, string Regla);

internal sealed record ConciliacionControlCrudo(string Codigo, string Nivel, string Mensaje,
    string? Hoja = null, int? Fila = null, decimal? Esperado = null, decimal? Obtenido = null);

internal sealed record ConciliacionCrudoNormalizado(string Proveedor, string VersionImportador,
    DateTime? FechaDocumento, IReadOnlyList<ConciliacionMovimientoCrudo> Movimientos,
    IReadOnlyList<ConciliacionControlCrudo> Controles)
{
    public bool Valido => Controles.All(c => c.Nivel != "ERROR");
    public int Transacciones => Movimientos.Count(m => m.Tipo == "TRANSACCION");
    public int Lotes => Movimientos.Count(m => m.Tipo == "LOTE");
    public decimal BrutoTransacciones => Movimientos.Where(m => m.Tipo == "TRANSACCION").Sum(m => m.Bruto ?? 0);
    public decimal BrutoLotes => Movimientos.Where(m => m.Tipo == "LOTE").Sum(m => m.Bruto ?? 0);
    public decimal ComisionLotes => Movimientos.Where(m => m.Tipo == "LOTE").Sum(m => m.Comision ?? 0);
    public decimal NetoReportado => Movimientos.Where(m => m.Tipo == (Proveedor == "VISANET" ? "PAGO" : "LOTE"))
        .Sum(m => Proveedor == "VISANET" ? Math.Abs(m.Neto ?? 0) : m.Neto ?? 0);
    public int ImportesRecuperados => Movimientos.Sum(m => m.Evidencia.Count);
}
