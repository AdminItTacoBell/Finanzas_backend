using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<bool> DecidirCajaAsync(int id, AccionCaja accion, string? comentario, ContextoOperacion contexto, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteCajaAsync(conexion, tx, id, ct);
        if (expediente is null)
            return false;
        var datos = DatosRevisionCaja(id, contexto);
        var gerencia = expediente.IdEstadoActual is 1000 or 1001;
        var rechazado = expediente.IdEstadoActual is 1002 or 1006;
        var permitido = accion switch
        {
            AccionCaja.Enviar or AccionCaja.FinalizarGerente => gerencia,
            AccionCaja.RevertirGerente => expediente.IdEstadoActual == 1002,
            AccionCaja.Reenviar => rechazado,
            AccionCaja.AprobarFinanzas or AccionCaja.RechazarFinanzas => expediente.IdEstadoActual == 1004,
            AccionCaja.RevertirFinanzas => expediente.IdEstadoActual == 1006,
            _ => false
        };
        if (!permitido)
            throw new EscrituraChequeInvalidaException("La liquidación no admite esta acción en su estado actual.");
        if (accion is AccionCaja.Enviar or AccionCaja.Reenviar && expediente.IdUsuarioSolicitante != datos.Usuario)
            throw new EscrituraChequeInvalidaException("Solo el solicitante puede enviar su propia liquidación.");
        var detalles = await LeerDetallesCajaAsync(conexion, tx, id, ct);
        if (accion is AccionCaja.Enviar or AccionCaja.FinalizarGerente or AccionCaja.RevertirGerente or AccionCaja.Reenviar)
            ValidarPlazoGerenciaCaja(detalles, datos.Fecha.AddHours(-6).Date);
        var decision = ResolverDecisionCaja(accion, expediente, detalles, LimpiarTextoCaja(comentario, 300));
        if (accion == AccionCaja.AprobarFinanzas)
        {
            var fechaPago = LimiteQuincena(detalles.Min(x => x.FechaGasto), 18, 3);
            await conexion.ExecuteAsync(new CommandDefinition("""
                INSERT finanzas.LiquidacionReintegro (idLiquidacion,montoReintegro,fechaProgramadaPago,idEstado,observaciones)
                VALUES (@Id,@Monto,@FechaPago,1300,'Reintegro generado automaticamente al aprobar finanzas.');
                """, new { datos.Id, decision.Monto, FechaPago = fechaPago }, tx, cancellationToken: ct));
        }
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET idEstadoActual=@Estado,
                idUsuarioAprobador=CASE WHEN @Reenviar=1 THEN NULL WHEN @Gerente=1 THEN @Usuario ELSE idUsuarioAprobador END,
                montoAprobado=CASE WHEN @Reenviar=1 THEN NULL ELSE COALESCE(@Monto,montoAprobado) END,
                fechaAprobacion=CASE WHEN @Reenviar=1 THEN NULL WHEN @Aprobar=1 THEN @Fecha ELSE fechaAprobacion END,
                fechaEnvio=CASE WHEN @Enviar=1 THEN @Fecha ELSE fechaEnvio END,
                modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;

            IF @Restablecer=1
                UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=1100,motivoRechazo=NULL,montoAprobado=NULL,
                    modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;
            IF @RevertirFinanzas=1
                UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=1101,motivoRechazo=NULL,montoAprobado=monto,
                    modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id AND idEstadoDetalle IN (1103,1104);

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,@Estado,@Comentario,@Usuario,@Fecha);
            """, new { datos.Id, datos.Usuario, datos.Fecha, decision.Estado, decision.Monto, decision.Comentario,
                Reenviar = accion == AccionCaja.Reenviar, Gerente = accion == AccionCaja.FinalizarGerente,
                Aprobar = decision.Estado is 1004 or 1007 && accion != AccionCaja.RevertirFinanzas, Enviar = accion is AccionCaja.Enviar or AccionCaja.Reenviar,
                Restablecer = accion is AccionCaja.RevertirGerente or AccionCaja.Reenviar, RevertirFinanzas = accion == AccionCaja.RevertirFinanzas },
            tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, datos, decision.Accion, decision.Codigo,
            decision.Comentario, accion is AccionCaja.AprobarFinanzas or AccionCaja.RechazarFinanzas ? new { Comentario = comentario } : null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<CajaChicaRevisada?> RevisarDetalleCajaAsync(int id, int idDetalle, RevisionDetalleCaja solicitud,
        bool puedeGerencia, bool puedeFinanzas, ContextoOperacion contexto, CancellationToken ct)
    {
        var estado = solicitud.EstadoDetalle.Trim().ToUpperInvariant();
        if (estado is not ("APROBADO" or "RECHAZADO"))
            throw new EscrituraChequeInvalidaException("El estado del detalle debe ser APROBADO o RECHAZADO.");
        var motivo = estado == "RECHAZADO" ? LimpiarTextoCaja(solicitud.MotivoRechazo, 255) : null;
        if (estado == "RECHAZADO" && motivo is null)
            throw new EscrituraChequeInvalidaException("Debes ingresar un motivo al rechazar una factura.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteCajaAsync(conexion, tx, id, ct);
        if (expediente is null)
            return null;
        var gerencia = expediente.IdEstadoActual is 1000 or 1001;
        if (!gerencia && expediente.IdEstadoActual != 1004)
            throw new EscrituraChequeInvalidaException("Solo se pueden revisar facturas de liquidaciones en revisión de gerente o de finanzas.");
        if (gerencia ? !puedeGerencia : !puedeFinanzas)
            throw new EscrituraChequeInvalidaException("No tienes permiso para revisar facturas en esta etapa.");
        if (gerencia && solicitud.IdCuentaContable.HasValue)
            throw new EscrituraChequeInvalidaException("El tipo de gasto se asigna únicamente en Validación Financiera.");
        var datos = DatosRevisionCaja(id, contexto);
        var detalles = await LeerDetallesCajaAsync(conexion, tx, id, ct);
        if (gerencia)
            ValidarPlazoGerenciaCaja(detalles, datos.Fecha.AddHours(-6).Date);
        var detalle = detalles.SingleOrDefault(x => x.IdLiquidacionDetalle == idDetalle);
        if (detalle is null)
            return null;
        if (!gerencia && detalle.IdEstadoDetalle is not (1101 or 1103 or 1104))
            throw new EscrituraChequeInvalidaException(detalle.IdEstadoDetalle == 1102
                ? "Una factura rechazada por gerente no pasa a revisión de finanzas."
                : "Solo se pueden revisar en Finanzas las facturas aprobadas por gerente.");

        var aprobado = estado == "APROBADO";
        var cuenta = detalle.IdCuentaContable;
        if (!gerencia && aprobado)
        {
            cuenta = solicitud.IdCuentaContable ?? cuenta
                ?? throw new EscrituraChequeInvalidaException("Selecciona el tipo de gasto en Validación Financiera antes de aprobar el documento.");
            var existe = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(*) FROM finanzas.CuentaContable
                WHERE idCuentaContable=@Cuenta AND idUbicacion=@Ubicacion AND tipo='CAJA_CHICA' AND estado=1;
                """, new { Cuenta = cuenta, Ubicacion = expediente.IdUbicacion }, tx, cancellationToken: ct));
            if (existe == 0)
                throw new EscrituraChequeInvalidaException("La cuenta contable seleccionada no pertenece a la tienda de esta liquidación o no está activa.");
        }
        var (destino, codigo) = (gerencia, aprobado) switch
        {
            (true, true) => (1101, "APROBADA_GERENTE"),
            (true, false) => (1102, "RECHAZADA_GERENTE"),
            (false, true) => (1103, "APROBADA_FINANZAS"),
            _ => (1104, "RECHAZADA_FINANZAS")
        };
        var etapa = gerencia ? "GERENTE" : "FINANZAS";
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=@Destino,idCuentaContable=@Cuenta,motivoRechazo=@Motivo,
                montoAprobado=CASE WHEN @Aprobado=1 THEN monto ELSE 0 END,modificadoPor=@Usuario,fechaModificado=@Fecha
            WHERE idLiquidacionDetalle=@Detalle;

            INSERT finanzas.LiquidacionAuditoria (idLiquidacion,tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT d.idLiquidacion,'LiquidacionDetalle',CONVERT(varchar(20),d.idLiquidacionDetalle),@Accion,
                (SELECT d.idLiquidacionDetalle,d.idLiquidacion,d.idDescripcionLiquidacion,d.idCuentaContable,d.idFacturaSat,d.idDocumentoNoFiscal,
                    d.idDepartamento,d.fechaGasto,d.concepto,d.descripcion,d.monto,d.montoAprobado,d.idEstadoDetalle,d.motivoRechazo,
                    d.numeroPlaca,d.kilometraje,d.nombreLiquidador,d.creadoPor,d.fechaCreado,d.modificadoPor,d.fechaModificado,
                    @Codigo AS estadoDetalle FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                @Descripcion,@Usuario,@Fecha,@IpOrigen,@Solicitud
            FROM finanzas.LiquidacionDetalle d WHERE d.idLiquidacionDetalle=@Detalle;
            """, new { Destino = destino, Cuenta = cuenta, Motivo = motivo, Aprobado = aprobado, datos.Usuario, datos.Fecha,
                Detalle = idDetalle, Codigo = codigo, Accion = $"{(aprobado ? "APROBAR" : "RECHAZAR")}_DETALLE_{etapa}",
                Descripcion = $"Detalle {estado.ToLowerInvariant()} por {etapa.ToLowerInvariant()}.",
                datos.IpOrigen, Solicitud = JsonSerializer.Serialize(solicitud, RegistroExpedienteSql.JsonAuditoria) }, tx, cancellationToken: ct));
        SaldoChequeActualizado? saldo = null;
        if (!aprobado && detalle.IdEstadoDetalle is not (1102 or 1104 or 1106))
        {
            saldo = await conexion.QuerySingleOrDefaultAsync<SaldoChequeActualizado>(new CommandDefinition("""
                UPDATE c SET saldoActual=c.saldoActual+@Monto,modificadoPor=@Usuario,fechaModificado=@Fecha
                OUTPUT INSERTED.idCheque,INSERTED.saldoActual
                FROM finanzas.Cheque c JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=c.idTipoLiquidacion
                WHERE c.idCheque=@Cheque AND c.idUbicacion=@Ubicacion AND t.codigo='CAJA_CHICA_RESTAURANTE';
                """, new { detalle.Monto, datos.Usuario, datos.Fecha, Cheque = expediente.IdCheque, Ubicacion = expediente.IdUbicacion },
                tx, cancellationToken: ct)) ?? throw new EscrituraChequeInvalidaException("No se encontró el fondo de Caja Chica de esta tienda para devolver el gasto rechazado.");
        }
        await tx.CommitAsync(ct);
        return new(saldo);
    }

    public async Task<CajaChicaRevisada?> CorregirCajaAsync(int id, CorreccionCajaChica solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.Detalles is not { Count: > 0 } cambios)
            throw new EscrituraChequeInvalidaException("Debes enviar al menos una factura para corregir la liquidación.");
        if (cambios.Any(x => string.IsNullOrWhiteSpace(x.Concepto) || x.Concepto.Trim().Length > 250))
            throw new EscrituraChequeInvalidaException("Todas las facturas corregidas deben incluir un concepto del gasto de hasta 250 caracteres.");
        var idsFactura = cambios.Select(x => x.IdFacturaSat).Distinct().Order().ToArray();
        if (idsFactura.Length != cambios.Count)
            throw new EscrituraChequeInvalidaException("No puedes repetir la misma factura dentro de la misma liquidación.");
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteCajaAsync(conexion, tx, id, ct);
        if (expediente is null)
            return null;
        var datos = DatosRevisionCaja(id, contexto);
        if (expediente.IdUsuarioSolicitante != datos.Usuario)
            throw new EscrituraChequeInvalidaException("Solo el solicitante puede corregir una liquidación rechazada.");
        if (expediente.IdEstadoActual is not (1002 or 1006))
            throw new EscrituraChequeInvalidaException("Solo se pueden corregir liquidaciones rechazadas por gerente o finanzas.");
        var detalles = await LeerDetallesCajaAsync(conexion, tx, id, ct);
        if (!detalles.Select(x => x.IdLiquidacionDetalle).Order().SequenceEqual(cambios.Select(x => x.IdLiquidacionDetalle).Order()))
            throw new EscrituraChequeInvalidaException("La corrección recibida no coincide con el detalle actual de la liquidación.");
        var facturas = await RegistroExpedienteSql.LeerFacturasAsync(conexion, tx, idsFactura, ct, id);
        foreach (var factura in facturas.Values)
            ValidarQuincenaCaja(factura.FechaEmision.Date, datos.Fecha.AddHours(-6).Date);
        var cheque = expediente.IdCheque is int idCheque ? await LeerChequeParaEscrituraAsync(conexion, tx, idCheque, ct) : null;
        if (cheque is null)
            throw new EscrituraChequeInvalidaException("La liquidación no tiene cheque asociado para recalcular el saldo.");
        var monto = facturas.Values.Sum(x => x.MontoTotal);
        var saldo = cheque.SaldoActual - (monto - detalles.Sum(x => x.Monto));
        if (saldo < -SobregiroMaximoCaja)
            throw new EscrituraChequeInvalidaException($"El fondo de caja chica solo permite un sobregiro máximo de Q{SobregiroMaximoCaja:N2}. Ajusta la corrección para continuar.");
        foreach (var cambio in cambios)
        {
            var factura = facturas[cambio.IdFacturaSat];
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.LiquidacionDetalle SET idFacturaSat=@Factura,idDocumentoNoFiscal=NULL,fechaGasto=CONVERT(date,@Emision),
                    concepto=@Concepto,descripcion=@Descripcion,monto=@Monto,modificadoPor=@Usuario,fechaModificado=@Fecha
                WHERE idLiquidacionDetalle=@Detalle;
                """, new { Factura = cambio.IdFacturaSat, Emision = factura.FechaEmision, Concepto = cambio.Concepto.Trim(),
                    Descripcion = LimpiarTextoCaja(cambio.Descripcion, 500), Monto = factura.MontoTotal, datos.Usuario, datos.Fecha,
                    Detalle = cambio.IdLiquidacionDetalle }, tx, cancellationToken: ct));
        }
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Cheque SET saldoActual=@Saldo,modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idCheque=@Cheque;
            UPDATE finanzas.Liquidacion SET montoTotal=@Monto,montoAprobado=NULL,modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;
            """, new { Saldo = saldo, Cheque = cheque.IdCheque, Monto = monto, datos.Usuario, datos.Fecha, datos.Id },
            tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, datos, "CORREGIR_RECHAZADA",
            expediente.IdEstadoActual == 1002 ? "RECHAZADA_GERENTE" : "RECHAZADA_FINANZAS", "Liquidacion rechazada corregida por el solicitante.",
            solicitud, ct);
        await tx.CommitAsync(ct);
        return new(new(cheque.IdCheque, saldo));
    }

    private static DatosDecisionCaja ResolverDecisionCaja(AccionCaja accion, ExpedienteRevisionCaja expediente,
        IReadOnlyList<DetalleRevisionCaja> detalles, string? comentario)
    {
        if (accion == AccionCaja.FinalizarGerente && detalles.Any(x => x.IdEstadoDetalle is null or 1100))
            throw new EscrituraChequeInvalidaException("Debes aprobar o rechazar todas las facturas antes de finalizar.");
        if (accion is AccionCaja.AprobarFinanzas or AccionCaja.RechazarFinanzas && detalles.Any(x => x.IdEstadoDetalle == 1101))
            throw new EscrituraChequeInvalidaException("Aún hay facturas pendientes de validación financiera.");
        var aprobadas = detalles.Where(x => x.IdEstadoDetalle == 1103).ToArray();
        if (accion == AccionCaja.AprobarFinanzas && aprobadas.Length == 0)
            throw new EscrituraChequeInvalidaException("No hay facturas aprobadas por Finanzas. Usa el rechazo final si ninguna pasó la validación.");
        if (accion == AccionCaja.AprobarFinanzas && aprobadas.Any(x => x.IdCuentaContable is null))
            throw new EscrituraChequeInvalidaException("Todas las facturas aprobadas por Finanzas deben tener una cuenta contable asignada.");
        if (accion == AccionCaja.RechazarFinanzas && (comentario is null || aprobadas.Length > 0))
            throw new EscrituraChequeInvalidaException(comentario is null ? "Debes ingresar el motivo del rechazo."
                : "La liquidación aún tiene facturas aprobadas por Finanzas. Finalízala como aprobada para continuar con reintegro.");
        var aprobadasGerente = detalles.Where(x => x.IdEstadoDetalle == 1101).ToArray();
        var monto = aprobadas.Sum(x => x.Monto);
        return accion switch
        {
            AccionCaja.Enviar => new(1000, "REVISION_GERENTE", "ENVIAR", "Liquidacion enviada al gerente de area para revision.", null),
            AccionCaja.FinalizarGerente when aprobadasGerente.Length == 0 => new(1002, "RECHAZADA_GERENTE", "FINALIZAR_GERENTE",
                comentario ?? "Todas las facturas fueron rechazadas por el gerente.", 0),
            AccionCaja.FinalizarGerente => new(1004, "EN_REVISION_FINANZAS", "FINALIZAR_GERENTE",
                comentario ?? $"{aprobadasGerente.Length} de {detalles.Count} factura(s) aprobada(s). Enviada a revision de finanzas.",
                aprobadasGerente.Sum(x => x.Monto)),
            AccionCaja.RevertirGerente => new(1000, "REVISION_GERENTE", "REVERTIR_GERENTE",
                "Rechazo revertido por gerente. Facturas restablecidas a pendiente para nueva revision.", null),
            AccionCaja.Reenviar => new(1000, "REVISION_GERENTE", "REENVIAR_RECHAZADA", expediente.IdEstadoActual == 1006
                ? "Liquidacion corregida por el solicitante y reenviada para revision del gerente despues de rechazo de finanzas."
                : "Liquidacion corregida por el solicitante y reenviada para revision del gerente.", null),
            AccionCaja.AprobarFinanzas => new(1007, "PENDIENTE_PAGO", "APROBAR_FINANZAS",
                comentario ?? $"Liquidacion aprobada por finanzas. Monto aprobado: {monto:C2}.", monto),
            AccionCaja.RechazarFinanzas => new(1006, "RECHAZADA_FINANZAS", "RECHAZAR_FINANZAS", comentario!, 0),
            _ => new(1004, "EN_REVISION_FINANZAS", "REVERTIR_FINANZAS", "Rechazo revertido por finanzas. Liquidacion devuelta a revision.", null)
        };
    }

    private static Task<ExpedienteRevisionCaja?> LeerExpedienteCajaAsync(DbConnection conexion, DbTransaction tx, int id, CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<ExpedienteRevisionCaja>(new CommandDefinition("""
            SELECT l.idEstadoActual,l.idUsuarioSolicitante,l.idCheque,l.idUbicacion
            FROM finanzas.Liquidacion l WITH (UPDLOCK,HOLDLOCK) JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            WHERE l.idLiquidacion=@Id AND t.codigo='CAJA_CHICA_RESTAURANTE';
            """, new { Id = id }, tx, cancellationToken: ct));

    private static async Task<IReadOnlyList<DetalleRevisionCaja>> LeerDetallesCajaAsync(DbConnection conexion, DbTransaction tx, int id, CancellationToken ct) =>
        (await conexion.QueryAsync<DetalleRevisionCaja>(new CommandDefinition("""
            SELECT idLiquidacionDetalle,idEstadoDetalle,idCuentaContable,fechaGasto,monto
            FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id;
            """, new { Id = id }, tx, cancellationToken: ct))).AsList();

    private static void ValidarPlazoGerenciaCaja(IReadOnlyList<DetalleRevisionCaja> detalles, DateTime hoy)
    {
        if (detalles.Count == 0)
            throw new EscrituraChequeInvalidaException("No se encontró la fecha del documento para validar el plazo de revisión del gerente.");
        var limite = LimiteQuincena(detalles.Min(x => x.FechaGasto), 17, 2);
        if (hoy > limite)
            throw new EscrituraChequeInvalidaException($"El plazo de revisión gerencial para esta quincena venció el {limite:dd/MM/yyyy}. Finanzas puede continuar con los expedientes aprobados dentro del plazo.");
    }

    private static DateTime LimiteQuincena(DateTime gasto, int diaMismoMes, int diaSiguienteMes) =>
        gasto.Day <= 15 ? new DateTime(gasto.Year, gasto.Month, diaMismoMes)
            : new DateTime(gasto.Year, gasto.Month, diaSiguienteMes).AddMonths(1);

    private static string? LimpiarTextoCaja(string? texto, int maximo) =>
        string.IsNullOrWhiteSpace(texto) ? null : Limitar(texto.Trim(), maximo);

    private static RegistroExpedienteSql.DatosRevision DatosRevisionCaja(int id, ContextoOperacion contexto) =>
        new(id, contexto.UsuarioId!.Value, DateTime.UtcNow, Limitar(contexto.IpOrigen, 50));

    private sealed record ExpedienteRevisionCaja(int? IdEstadoActual, int IdUsuarioSolicitante, int? IdCheque, int? IdUbicacion);
    private sealed record DetalleRevisionCaja(int IdLiquidacionDetalle, int? IdEstadoDetalle, int? IdCuentaContable, DateTime FechaGasto, decimal Monto);
    private sealed record DatosDecisionCaja(int Estado, string Codigo, string Accion, string Comentario, decimal? Monto);
}
