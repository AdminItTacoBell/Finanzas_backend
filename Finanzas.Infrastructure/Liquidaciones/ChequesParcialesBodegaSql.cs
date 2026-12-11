using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql : IParcialesBodega
{
    private const string AccionFinalizarParcial = "FINALIZAR_PARCIAL_VB";
    private static readonly JsonSerializerOptions JsonParciales = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ChequeParcialBodega>> ChequesAsync(AlcanceParcialesBodega alcance, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = Parametros(1, 1, null, referencias);
        parametros.Add("Usuario", alcance.Usuario);
        parametros.Add("ConsultaGlobal", alcance.ConsultaGlobal);
        await using var conexion = conexiones.CreateConnection();
        return (await conexion.QueryAsync<ChequeParcialBodega>(new CommandDefinition("""
            SELECT c.idCheque, c.numeroCheque, u.nombre AS nombreOperador
            FROM finanzas.Cheque c
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = c.idTipoLiquidacion
            JOIN OPENJSON(@AdministracionJson, '$.Usuario') WITH (idUsuario int, nombre nvarchar(200)) u
                ON u.idUsuario = c.idUsuarioAsignado
            WHERE t.codigo = 'VIATICO_BODEGA' AND (@ConsultaGlobal = 1 OR c.idUsuarioAsignado = @Usuario)
            ORDER BY c.fechaAsignacion DESC, c.idCheque DESC;
            """, parametros, cancellationToken: ct))).AsList();
    }

    public async Task<ParcialesBodega> ConsultarAsync(int idCheque, AlcanceParcialesBodega alcance, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var cheque = await CargarChequeParcialesAsync(conexion, idCheque, null, ct);
        AutorizarParciales(cheque, alcance);
        return await CargarParcialesAsync(conexion, cheque, alcance, null, ct);
    }

    public async Task<CapturaParcialBodega> FinalizarAsync(int idCheque, FinalizarParcialBodega solicitud, AlcanceParcialesBodega alcance,
        ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.NumeroParcial < 1 || solicitud.IdentificadorOperacion == Guid.Empty)
            throw new ArgumentException("El parcial y el identificador de operación son obligatorios.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cheque = await CargarChequeParcialesAsync(conexion, idCheque, transaccion, ct);
        if (!alcance.Operador || cheque.IdUsuarioAsignado != alcance.Usuario)
            throw new UnauthorizedAccessException("Solo el operador asignado puede finalizar la captura de este cheque.");

        var cortes = await CargarCortesAsync(conexion, idCheque, transaccion, ct);
        var repetido = cortes.FirstOrDefault(x => x.Corte.IdentificadorOperacion == solicitud.IdentificadorOperacion);
        if (repetido is not null)
        {
            if (repetido.Corte.NumeroParcial != solicitud.NumeroParcial)
                throw new InvalidOperationException("La operación ya corresponde a otro parcial.");
            var anterior = await CargarParcialesAsync(conexion, cheque, alcance, transaccion, ct);
            await transaccion.CommitAsync(ct);
            return new(anterior, false);
        }

        if (!ChequeAbierto(cheque))
            throw new InvalidOperationException("El cheque no está disponible para finalizar capturas.");

        var actual = ParcialActual(cortes);
        if (actual != solicitud.NumeroParcial)
            throw new InvalidOperationException($"La captura ya cambió. El parcial actual es {actual}. Actualiza la pantalla.");
        var tieneFacturas = await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.Liquidacion WHERE idCheque = @idCheque AND numeroParcial = @actual
            ) THEN 1 ELSE 0 END AS bit);
            """, new { idCheque, actual }, transaccion, cancellationToken: ct));
        if (!tieneFacturas)
            throw new InvalidOperationException("Registra al menos una factura antes de finalizar la captura de este parcial.");

        var ip = contexto.IpOrigen;
        await conexion.ExecuteAsync(new CommandDefinition("""
            INSERT finanzas.LiquidacionAuditoria (tablaAfectada, idRegistroAfectado, accion,
                usuarioAccion, fechaAccion, ipOrigen, descripcion, detalleJson)
            VALUES ('Cheque', @registro, @accion, @usuario, @fecha, @ipOrigen, @descripcion, @detalle);
            """, new
        {
            registro = idCheque.ToString(CultureInfo.InvariantCulture), accion = AccionFinalizarParcial,
            usuario = alcance.Usuario, fecha = DateTime.UtcNow, ipOrigen = ip is { Length: > 50 } ? ip[..50] : ip,
            descripcion = $"Captura de Parcial {actual} finalizada. Se inicia Parcial {checked(actual + 1)}; aprobaciones independientes.",
            detalle = JsonSerializer.Serialize(solicitud, JsonParciales)
        }, transaccion, cancellationToken: ct));
        var resultado = await CargarParcialesAsync(conexion, cheque, alcance, transaccion, ct);
        await transaccion.CommitAsync(ct);
        return new(resultado, true);
    }

    private static async Task<ChequeParaParciales> CargarChequeParcialesAsync(DbConnection conexion, int idCheque,
        DbTransaction? transaccion, CancellationToken ct)
    {
        var bloqueo = transaccion is null ? "" : "WITH (UPDLOCK, HOLDLOCK)";
        return await conexion.QuerySingleOrDefaultAsync<ChequeParaParciales>(new CommandDefinition($"""
            SELECT c.idCheque, c.numeroCheque, c.idUsuarioAsignado, c.idTipoLiquidacion, c.idEstado
            FROM finanzas.Cheque c {bloqueo}
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = c.idTipoLiquidacion
            WHERE c.idCheque = @idCheque AND t.codigo = 'VIATICO_BODEGA';
            """, new { idCheque }, transaccion, cancellationToken: ct))
            ?? throw new KeyNotFoundException("No existe el cheque de Viáticos de Bodega.");
    }

    private static void AutorizarParciales(ChequeParaParciales cheque, AlcanceParcialesBodega alcance)
    {
        if (!alcance.ConsultaGlobal && cheque.IdUsuarioAsignado != alcance.Usuario)
            throw new UnauthorizedAccessException("No tienes permiso para realizar esta acción sobre el cheque.");
    }

    private static async Task<ParcialesBodega> CargarParcialesAsync(DbConnection conexion, ChequeParaParciales cheque,
        AlcanceParcialesBodega alcance, DbTransaction? transaccion, CancellationToken ct)
    {
        var cortes = await CargarCortesAsync(conexion, cheque.IdCheque, transaccion, ct);
        var filas = await conexion.QueryAsync<FilaFacturaParcial>(new CommandDefinition("""
            SELECT d.idLiquidacionDetalle, ISNULL(l.numeroParcial, 1) AS numeroParcial,
                l.numeroLiquidacion, f.serie, COALESCE(f.numeroFactura, n.numeroDocumento, 'Sin documento') AS numeroFactura,
                CASE WHEN f.idFacturaSat IS NULL THEN 'Documento no fiscal' ELSE f.nombreEmisor END AS proveedor,
                COALESCE(f.fechaEmision, n.fechaEmision, d.fechaGasto) AS fechaFactura,
                l.fechaCreado, d.concepto, d.monto, COALESCE(d.montoAprobado, d.monto) AS montoAprobado,
                l.idEstadoActual, d.idEstadoDetalle
            FROM finanzas.Liquidacion l
            JOIN finanzas.LiquidacionDetalle d ON d.idLiquidacion = l.idLiquidacion
            LEFT JOIN finanzas.FacturaSat f ON f.idFacturaSat = d.idFacturaSat
            LEFT JOIN finanzas.DocumentoNoFiscal n ON n.idDocumentoNoFiscal = d.idDocumentoNoFiscal
            WHERE l.idCheque = @IdCheque AND l.idTipoLiquidacion = @IdTipoLiquidacion
            ORDER BY l.numeroParcial, l.fechaCreado, d.idLiquidacionDetalle;
            """, new { cheque.IdCheque, cheque.IdTipoLiquidacion }, transaccion, cancellationToken: ct));

        var fechasCorte = cortes.GroupBy(x => x.Corte.NumeroParcial)
            .ToDictionary(x => x.Key, x => (DateTime?)x.Max(c => c.Fecha));
        var terminal = cheque.IdEstado is 1204 or 1205;
        var parciales = filas.Select(ProyectarFactura).GroupBy(x => x.NumeroParcial).OrderByDescending(x => x.Key)
            .Select(x => new ParcialBodega(x.Key, terminal || fechasCorte.ContainsKey(x.Key), x.Count(), x.Sum(f => f.Monto),
                x.Sum(f => f.MontoAprobado), x.Count(f => f.PendienteRevision), fechasCorte.GetValueOrDefault(x.Key), x.ToArray())).ToArray();
        var operadorAsignado = alcance.Operador && cheque.IdUsuarioAsignado == alcance.Usuario;
        return new(cheque.IdCheque, cheque.NumeroCheque, ParcialActual(cortes), operadorAsignado && ChequeAbierto(cheque),
            alcance.ExportacionGlobal || operadorAsignado, parciales);
    }

    private static FacturaParcialBodega ProyectarFactura(FilaFacturaParcial fila)
    {
        var aprobada = fila.IdEstadoActual is 1005 or 1011 && fila.IdEstadoDetalle is 1103 or 1105;
        var rechazada = fila.IdEstadoActual is 1002 or 1006 || fila.IdEstadoDetalle is 1102 or 1104 or 1106;
        var estado = aprobada ? "Aprobada Finanzas" : rechazada ? "Rechazada"
            : fila.IdEstadoActual == 1000 ? "Pendiente de Gerencia" : "Pendiente de Finanzas";
        return new(fila.IdLiquidacionDetalle, fila.NumeroParcial, fila.NumeroLiquidacion, fila.Serie, fila.NumeroFactura,
            fila.Proveedor, fila.FechaFactura, DateTime.SpecifyKind(fila.FechaCreado.AddHours(-6), DateTimeKind.Unspecified),
            fila.Concepto, fila.Monto, aprobada ? fila.MontoAprobado : 0, estado, aprobada, !aprobada && !rechazada);
    }

    private static async Task<CorteRegistrado[]> CargarCortesAsync(DbConnection conexion, int idCheque, DbTransaction? transaccion, CancellationToken ct)
    {
        var filas = await conexion.QueryAsync<AuditoriaParcial>(new CommandDefinition("""
            SELECT detalleJson, fechaAccion FROM finanzas.LiquidacionAuditoria
            WHERE tablaAfectada = 'Cheque' AND idRegistroAfectado = @registro AND accion = @accion;
            """, new { registro = idCheque.ToString(CultureInfo.InvariantCulture), accion = AccionFinalizarParcial },
            transaccion, cancellationToken: ct));
        return filas.Select(x =>
        {
            var corte = JsonSerializer.Deserialize<FinalizarParcialBodega>(x.DetalleJson ?? "null", JsonParciales);
            if (corte is not { NumeroParcial: > 0 })
                throw new InvalidOperationException("No se pudo identificar el corte del parcial. Revisa su auditoría.");
            return new CorteRegistrado(corte, x.FechaAccion);
        }).ToArray();
    }

    private static bool ChequeAbierto(ChequeParaParciales cheque) => cheque.IdEstado is EstadoChequeAsignado or EstadoChequeEnUso;
    private static int ParcialActual(CorteRegistrado[] cortes) => cortes.Length == 0 ? 1 : checked(cortes.Max(x => x.Corte.NumeroParcial) + 1);

    private sealed record ChequeParaParciales(int IdCheque, string NumeroCheque, int IdUsuarioAsignado, int IdTipoLiquidacion, int IdEstado);
    private sealed record AuditoriaParcial(string? DetalleJson, DateTime FechaAccion);
    private sealed record CorteRegistrado(FinalizarParcialBodega Corte, DateTime Fecha);
    private sealed record FilaFacturaParcial(int IdLiquidacionDetalle, int NumeroParcial, string NumeroLiquidacion, string? Serie,
        string NumeroFactura, string Proveedor, DateTime FechaFactura, DateTime FechaCreado, string Concepto, decimal Monto,
        decimal MontoAprobado, int IdEstadoActual, int? IdEstadoDetalle);
}
