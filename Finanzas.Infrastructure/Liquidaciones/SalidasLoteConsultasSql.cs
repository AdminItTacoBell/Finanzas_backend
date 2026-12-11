using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ListadosLiquidacionesSql : ISalidasLote
{
    public async Task<CatalogoPagina<SalidaLotePendiente>> PendientesAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct)
    {
        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        var pagina = await ConsultarAsync<FilaSalidaPendiente, SalidaLotePendiente>($"{PrefijoSalidaLote(tipo)}_SalidasLotePendientes",
            Basicos(consulta.Page, consulta.PageSize, consulta.SearchTerm), x => new(x.IdLiquidacionReintegro, x.IdLiquidacion,
                x.NumeroLiquidacion, x.NombreUbicacion, x.SolicitanteNombre, x.MontoReintegro, x.IdUsuarioCuentaBancaria,
                x.CuentaNombre, x.CuentaNumero, x.BancoNombre, x.EstadoReintegro, x.EstadoActual, x.FechaCreado,
                x.FechaAprobacion, x.FechaProgramadaPago), ct, referencias);
        if (tipo != TipoSalidaLote.CajaChica || pagina.Items.Count == 0)
            return pagina;

        await using var conexion = conexiones.CreateConnection();
        var codigos = await conexion.QueryAsync<CodigoTiendaSalida>(new CommandDefinition("""
            SELECT l.idLiquidacion, u.codigoUbicacion FROM finanzas.Liquidacion l
            JOIN OPENJSON(@Ubicaciones) WITH (idUbicacion int, codigoUbicacion nvarchar(30)) u ON u.idUbicacion = l.idUbicacion
            JOIN OPENJSON(@Ids) i ON l.idLiquidacion = TRY_CONVERT(int, i.value);
            """, new { Ubicaciones = referencias["Ubicacion"]?.ToJsonString() ?? "[]",
                Ids = JsonSerializer.Serialize(pagina.Items.Select(x => x.IdLiquidacion)) }, cancellationToken: ct));
        var porLiquidacion = codigos.ToDictionary(x => x.IdLiquidacion, x => x.CodigoUbicacion);
        return pagina with { Items = pagina.Items.Select(x => x with { CodigoUbicacion = porLiquidacion.GetValueOrDefault(x.IdLiquidacion) }).ToArray() };
    }

    public Task<CatalogoPagina<SalidaLoteResumen>> ListarAsync(TipoSalidaLote tipo, ConsultaSalidasLote consulta, CancellationToken ct) =>
        ConsultarAsync<FilaSalida, SalidaLoteResumen>($"{PrefijoSalidaLote(tipo)}_SalidasLote",
            Basicos(consulta.Page, consulta.PageSize, consulta.SearchTerm), x =>
                new(x.IdLiquidacionSalidaLote, x.NumeroLote, x.TipoSalida, x.MontoTotal, x.CantidadRegistros,
                    x.Estado, x.Observaciones, x.GeneradoPor, x.NombreGeneradoPor, x.FechaGeneracion)
                { ResumenTiendas = x.ResumenTiendas }, ct);

    public async Task<DetalleSalidaLote?> DetalleAsync(TipoSalidaLote tipo, int idLote, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        return await LeerDetalleSalidaAsync(conexion, tipo, idLote, ct);
    }

    private async Task<DetalleSalidaLote?> LeerDetalleSalidaAsync(IDbConnection conexion, TipoSalidaLote tipo, int idLote,
        CancellationToken ct, JsonObject? referencias = null, IDbTransaction? transaccion = null)
    {
        using var datos = await EjecutarAsync(conexion, $"{PrefijoSalidaLote(tipo)}_SalidaLoteDetalle",
            new DynamicParameters(new { IdLiquidacionSalidaLote = idLote }), ct, referencias, transaccion);
        var salida = await datos.ReadSingleOrDefaultAsync<FilaSalida>();
        if (salida is null)
            return null;
        var detalles = (await datos.ReadAsync<FilaDetalleSalida>()).Select(x => new LiquidacionEnLote(x.IdLiquidacionSalidaLoteDetalle,
            x.IdLiquidacion, x.IdLiquidacionReintegro, x.NumeroLiquidacion, x.FechaLiquidacion, x.Proveedor, x.MontoIncluido,
            x.EstadoDetalle, x.CuentaNombre, x.CuentaNumero, x.BancoNombre, x.FechaProgramadaPago)).ToArray();
        return new(salida.IdLiquidacionSalidaLote, salida.NumeroLote, salida.TipoSalida, salida.MontoTotal, salida.CantidadRegistros,
            salida.Estado, salida.Observaciones, salida.GeneradoPor, salida.NombreGeneradoPor, salida.FechaGeneracion,
            salida.NombreUbicacion ?? "Sin ubicacion", detalles);
    }

    private static string PrefijoSalidaLote(TipoSalidaLote tipo) =>
        tipo == TipoSalidaLote.CajaChica ? "finanzas.sp_CajaChicaRestaurante" : "finanzas.sp_ViaticosOficina";

    public async Task<ExportacionLoteOficina?> PrepararExportacionOficinaAsync(int idLote, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT TOP(1) lote.numeroLote, lote.generadoPor, l.fechaLiquidacion
            FROM finanzas.LiquidacionSalidaLote lote
            JOIN finanzas.LiquidacionSalidaLoteDetalle d ON d.idLiquidacionSalidaLote=lote.idLiquidacionSalidaLote
            JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
            WHERE lote.idLiquidacionSalidaLote=@IdLote AND lote.tipoSalida='VIATICO_OFICINA'
            ORDER BY d.idLiquidacionSalidaLoteDetalle;

            SELECT DISTINCT l.idUsuarioSolicitante
            FROM finanzas.LiquidacionSalidaLoteDetalle d
            JOIN finanzas.Liquidacion l ON l.idLiquidacion=d.idLiquidacion
            WHERE d.idLiquidacionSalidaLote=@IdLote;
            """, new { IdLote = idLote }, cancellationToken: ct));
        var header = await datos.ReadSingleOrDefaultAsync<EncabezadoExportacionOficina>();
        if (header is null)
            return null;
        var ids = (await datos.ReadAsync<int>()).ToArray();
        var directorio = await erp.PostAsync<DirectorioPagoOficina>("api/internal/finanzas/directorio-liquidaciones",
            new { IdsUsuarios = ids.Append(header.GeneradoPor).Distinct().ToArray(), IdsUbicaciones = Array.Empty<int>(), IncluirDatosPago = true }, ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió los datos para exportar el lote.");
        if (!directorio.Usuarios.Any(x => x.Id == header.GeneradoPor && x.Nombre is not null))
            return null;

        var referencias = await LeerReferenciasLiquidacionesAsync(ct);
        referencias["Usuario"] = JsonSerializer.SerializeToNode(directorio.Usuarios.Select(x => new
        {
            idUsuario = x.Id, nombre = x.Nombre, codigoEmpleado = x.CodigoEmpleado, correo = x.Correo
        }));
        using var exportacion = await EjecutarAsync(conexion, "finanzas.sp_ViaticosOficina_CargarDatosExportacion",
            new DynamicParameters(new { IdLiquidacionSalidaLote = idLote }), ct, referencias);
        var liquidaciones = (await exportacion.ReadAsync<FilaLiquidacionExportacion>()).Select(x =>
            new LiquidacionExportacionOficina(x.IdLiquidacion, x.MontoIncluido, x.NombreSolicitante, x.CodigoEmpleado,
                x.CorreoSolicitante, x.CodigoUbicacion, x.NumeroCuenta, x.NumeroSemana)).ToArray();
        var facturas = (await exportacion.ReadAsync<FilaFacturaExportacion>()).Select(x =>
            new FacturaExportacionOficina(x.IdLiquidacion, x.Serie, x.NumeroFactura, x.FechaEmision, x.NitEmisor, x.Monto,
                x.MontoAprobado, x.NumeroCuentaContable, x.NumeroSemanaFactura, x.IdDocumentoNoFiscal, x.NumeroDocumento)).ToArray();
        return new(header.NumeroLote, FormattableString.Invariant($"FECHA-{header.FechaLiquidacion:yyyyMMdd}"), liquidaciones, facturas);
    }

    private sealed record EncabezadoExportacionOficina(string NumeroLote, int GeneradoPor, DateTime FechaLiquidacion);
    private sealed record DirectorioPagoOficina(UsuarioPagoOficina[] Usuarios);
    private sealed record UsuarioPagoOficina(int Id, string? Nombre, string? CodigoEmpleado, string? Correo);

    private sealed class FilaLiquidacionExportacion
    {
        public int IdLiquidacion { get; init; }
        public decimal MontoIncluido { get; init; }
        public string NombreSolicitante { get; init; } = "";
        public string? CodigoEmpleado { get; init; }
        public string? CorreoSolicitante { get; init; }
        public string? CodigoUbicacion { get; init; }
        public string? NumeroCuenta { get; init; }
        public int? NumeroSemana { get; init; }
    }

    private sealed class FilaFacturaExportacion
    {
        public int IdLiquidacion { get; init; }
        public string? Serie { get; init; }
        public string? NumeroFactura { get; init; }
        public DateTime? FechaEmision { get; init; }
        public string? NitEmisor { get; init; }
        public decimal Monto { get; init; }
        public decimal? MontoAprobado { get; init; }
        public string? NumeroCuentaContable { get; init; }
        public int? NumeroSemanaFactura { get; init; }
        public int? IdDocumentoNoFiscal { get; init; }
        public string? NumeroDocumento { get; init; }
    }

    private sealed record CodigoTiendaSalida(int IdLiquidacion, string? CodigoUbicacion);
    private sealed class FilaSalida
    {
        public int IdLiquidacionSalidaLote { get; init; }
        public string NumeroLote { get; init; } = "";
        public string TipoSalida { get; init; } = "";
        public decimal MontoTotal { get; init; }
        public int CantidadRegistros { get; init; }
        public string Estado { get; init; } = "";
        public string? Observaciones { get; init; }
        public int GeneradoPor { get; init; }
        public string NombreGeneradoPor { get; init; } = "";
        public DateTime FechaGeneracion { get; init; }
        public string? NombreUbicacion { get; init; }
        public string? ResumenTiendas { get; init; }
    }

    private sealed class FilaSalidaPendiente
    {
        public int IdLiquidacion { get; init; }
        public string NumeroLiquidacion { get; init; } = "";
        public string EstadoActual { get; init; } = "";
        public DateTime FechaCreado { get; init; }
        public DateTime? FechaAprobacion { get; init; }
        public int IdLiquidacionReintegro { get; init; }
        public decimal MontoReintegro { get; init; }
        public int? IdUsuarioCuentaBancaria { get; init; }
        public string EstadoReintegro { get; init; } = "";
        public DateTime? FechaProgramadaPago { get; init; }
        public string SolicitanteNombre { get; init; } = "";
        public string NombreUbicacion { get; init; } = "";
        public string? CuentaNombre { get; init; }
        public string? CuentaNumero { get; init; }
        public string? BancoNombre { get; init; }
    }

    private sealed record FilaDetalleSalida(int IdLiquidacionSalidaLoteDetalle, int IdLiquidacion, int? IdLiquidacionReintegro,
        string NumeroLiquidacion, DateTime FechaLiquidacion, string Proveedor, decimal MontoIncluido, string EstadoDetalle,
        string? CuentaNombre, string? CuentaNumero, string? BancoNombre, DateTime? FechaProgramadaPago);
}
