using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<DetalleBodegaRevisado?> RevisarDetalleBodegaAsync(int id, int idDetalle, RevisionDetalleBodega solicitud,
        ContextoOperacion contexto, CancellationToken ct)
    {
        var estado = solicitud.EstadoDetalle.Trim().ToUpperInvariant();
        if (estado is not ("APROBADO" or "RECHAZADO"))
            throw new EscrituraChequeInvalidaException("El estado del detalle debe ser APROBADO o RECHAZADO.");
        var aprobado = estado == "APROBADO";
        var motivo = aprobado || string.IsNullOrWhiteSpace(solicitud.MotivoRechazo) ? null : Limitar(solicitud.MotivoRechazo.Trim(), 255);
        if (!aprobado && motivo is null)
            throw new EscrituraChequeInvalidaException("Debes ingresar un motivo al rechazar una factura.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteBodegaAsync(conexion, tx, id, ct);
        if (expediente is null)
            return null;
        var gerencia = expediente.IdEstadoActual == 1000;
        if (!gerencia && expediente.IdEstadoActual != 1004)
            throw new EscrituraChequeInvalidaException("Solo se pueden revisar facturas de liquidaciones en revisión de gerente o de finanzas.");

        var detalle = await conexion.QuerySingleOrDefaultAsync<DetalleRevisionBodega>(new CommandDefinition("""
            SELECT idEstadoDetalle,idDescripcionLiquidacion,idCuentaContable,monto
            FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id AND idLiquidacionDetalle=@Detalle;
            """, new { Id = id, Detalle = idDetalle }, tx, cancellationToken: ct));
        if (detalle is null)
            return null;
        if (!gerencia && detalle.IdEstadoDetalle is not (1101 or 1103 or 1104))
            throw new EscrituraChequeInvalidaException(detalle.IdEstadoDetalle == 1102
                ? "Una factura rechazada por gerente no pasa a revisión de finanzas."
                : "Solo se pueden revisar en finanzas las facturas aprobadas por gerente.");
        var cuenta = !gerencia && aprobado ? await ValidarCuentaRevisionBodegaAsync(conexion, tx, expediente, detalle, ct) : detalle.IdCuentaContable;
        var destino = (gerencia, aprobado) switch
        {
            (true, true) => (1101, "APROBADA_GERENTE", "APROBAR_DETALLE_GERENTE_VB"),
            (true, false) => (1102, "RECHAZADA_GERENTE", "RECHAZAR_DETALLE_GERENTE_VB"),
            (false, true) => (1103, "APROBADA_FINANZAS", "APROBAR_DETALLE_FINANZAS_VB"),
            _ => (1104, "RECHAZADA_FINANZAS", "RECHAZAR_DETALLE_FINANZAS_VB")
        };
        var ahora = DateTime.UtcNow;
        var usuario = contexto.UsuarioId!.Value;
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=@Estado,motivoRechazo=@Motivo,idCuentaContable=@Cuenta,
                montoAprobado=CASE WHEN @Aprobado=1 THEN monto ELSE 0 END,modificadoPor=@Usuario,fechaModificado=@Ahora
            WHERE idLiquidacionDetalle=@Detalle;

            INSERT finanzas.LiquidacionAuditoria (idLiquidacion,tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT d.idLiquidacion,'LiquidacionDetalle',CONVERT(varchar(20),d.idLiquidacionDetalle),@Accion,
                (SELECT d.idLiquidacionDetalle,d.idLiquidacion,d.idDescripcionLiquidacion,d.idCuentaContable,d.idFacturaSat,d.idDocumentoNoFiscal,
                    d.idDepartamento,d.fechaGasto,d.concepto,d.descripcion,d.monto,d.montoAprobado,d.idEstadoDetalle,d.motivoRechazo,
                    d.numeroPlaca,d.kilometraje,d.nombreLiquidador,d.creadoPor,d.fechaCreado,d.modificadoPor,d.fechaModificado,
                    @Codigo AS estadoDetalle FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                @Descripcion,@Usuario,@Ahora,@IpOrigen,@Solicitud
            FROM finanzas.LiquidacionDetalle d WHERE d.idLiquidacionDetalle=@Detalle;
            """, new { Detalle = idDetalle, Estado = destino.Item1, Motivo = motivo, Cuenta = cuenta, Aprobado = aprobado,
                Usuario = usuario, Ahora = ahora, Codigo = destino.Item2, Accion = destino.Item3,
                Descripcion = $"Detalle {estado.ToLowerInvariant()} por {(gerencia ? "gerente logistica" : "finanzas")}.",
                IpOrigen = Limitar(contexto.IpOrigen, 50), Solicitud = JsonSerializer.Serialize(solicitud, RegistroExpedienteSql.JsonAuditoria) },
            tx, cancellationToken: ct));

        SaldoChequeActualizado? saldo = null;
        if (!aprobado && detalle.IdEstadoDetalle != destino.Item1 && expediente.IdCheque is int idCheque)
            saldo = await conexion.QuerySingleOrDefaultAsync<SaldoChequeActualizado>(new CommandDefinition("""
                UPDATE finanzas.Cheque SET saldoActual=saldoActual+@Monto,modificadoPor=@Usuario,fechaModificado=@Ahora
                OUTPUT INSERTED.idCheque,INSERTED.saldoActual WHERE idCheque=@IdCheque;
                """, new { detalle.Monto, Usuario = usuario, Ahora = ahora, IdCheque = idCheque }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return new(saldo);
    }

    public async Task<bool> DecidirBodegaAsync(int id, AccionBodega accion, string? comentario, ContextoOperacion contexto, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteBodegaAsync(conexion, tx, id, ct);
        if (expediente is null)
            return false;

        var paso = accion switch
        {
            AccionBodega.FinalizarGerente => (1000, "Solo se puede finalizar la revisión de liquidaciones pendientes de revisión por gerente."),
            AccionBodega.RevertirGerente => (1002, "Solo se puede revertir un rechazo de gerente desde el estado Rechazada Gerente."),
            AccionBodega.AprobarFinanzas => (1004, "Solo se pueden aprobar liquidaciones en estado En Revisión Finanzas."),
            AccionBodega.RechazarFinanzas => (1004, "Solo se pueden rechazar liquidaciones en estado En Revisión Finanzas."),
            AccionBodega.RevertirFinanzas => (1006, "Solo se puede revertir un rechazo de finanzas desde el estado Rechazada Finanzas."),
            _ => throw new ArgumentOutOfRangeException(nameof(accion))
        };
        if (expediente.IdEstadoActual != paso.Item1)
            throw new EscrituraChequeInvalidaException(paso.Item2);
        var resumen = await conexion.QuerySingleAsync<ResumenRevisionBodega>(new CommandDefinition("""
            SELECT COUNT(*) AS total,
                COUNT(CASE WHEN idEstadoDetalle IS NULL OR idEstadoDetalle=1100 THEN 1 END) AS pendientesGerente,
                COUNT(CASE WHEN idEstadoDetalle=1101 THEN 1 END) AS aprobadasGerente,
                COUNT(CASE WHEN idEstadoDetalle=1103 THEN 1 END) AS aprobadasFinanzas,
                COUNT(CASE WHEN idEstadoDetalle=1103 AND idCuentaContable IS NULL THEN 1 END) AS aprobadasSinCuenta,
                COALESCE(SUM(CASE WHEN idEstadoDetalle=1101 THEN monto END),0) AS montoGerente,
                COALESCE(SUM(CASE WHEN idEstadoDetalle=1103 THEN monto END),0) AS montoFinanzas
            FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id;
            """, new { Id = id }, tx, cancellationToken: ct));
        var comentarioLimpio = string.IsNullOrWhiteSpace(comentario) ? null : Limitar(comentario.Trim(), 300);
        var decision = ResolverDecisionBodega(accion, resumen, comentarioLimpio);
        var revision = new RegistroExpedienteSql.DatosRevision(id, contexto.UsuarioId!.Value, DateTime.UtcNow, Limitar(contexto.IpOrigen, 50));
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET idEstadoActual=@Estado,
                idUsuarioAprobador=CASE WHEN @Gerente=1 THEN @Usuario ELSE idUsuarioAprobador END,
                montoAprobado=COALESCE(@Monto,montoAprobado),
                fechaAprobacion=CASE WHEN @Aprobar=1 THEN @Fecha ELSE fechaAprobacion END,
                modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;

            IF @RevertirGerente=1
                UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=1100,motivoRechazo=NULL,montoAprobado=NULL,
                    modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;
            IF @RevertirFinanzas=1
                UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=1101,motivoRechazo=NULL,montoAprobado=monto,
                    modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id AND idEstadoDetalle IN (1103,1104);

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,@Estado,@Comentario,@Usuario,@Fecha);
            """, new { revision.Id, revision.Usuario, revision.Fecha, decision.Estado, decision.Monto, decision.Comentario,
                Gerente = accion == AccionBodega.FinalizarGerente, Aprobar = decision.Estado is 1004 or 1005
                    && accion != AccionBodega.RevertirFinanzas, RevertirGerente = accion == AccionBodega.RevertirGerente,
                RevertirFinanzas = accion == AccionBodega.RevertirFinanzas }, tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, revision, decision.Accion, decision.Codigo,
            decision.Comentario, accion is AccionBodega.AprobarFinanzas or AccionBodega.RechazarFinanzas ? new { Comentario = comentario } : null, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static DecisionBodega ResolverDecisionBodega(AccionBodega accion, ResumenRevisionBodega resumen, string? comentario)
    {
        if (accion == AccionBodega.FinalizarGerente && resumen.PendientesGerente > 0)
            throw new EscrituraChequeInvalidaException($"Aún hay {resumen.PendientesGerente} factura(s) pendiente(s) de revisión. Debes aprobar o rechazar todas antes de finalizar.");
        if (accion == AccionBodega.RechazarFinanzas && comentario is null)
            throw new EscrituraChequeInvalidaException("Debes ingresar el motivo del rechazo.");
        if (accion is AccionBodega.AprobarFinanzas or AccionBodega.RechazarFinanzas && resumen.AprobadasGerente > 0)
            throw new EscrituraChequeInvalidaException($"Aún hay {resumen.AprobadasGerente} factura(s) pendiente(s) de validación financiera.");
        if (accion == AccionBodega.AprobarFinanzas && resumen.AprobadasFinanzas == 0)
            throw new EscrituraChequeInvalidaException("No hay facturas aprobadas por Finanzas. Usa el rechazo final si ninguna pasó la validación.");
        if (accion == AccionBodega.AprobarFinanzas && resumen.AprobadasSinCuenta > 0)
            throw new EscrituraChequeInvalidaException("Todas las facturas aprobadas por Finanzas deben tener una cuenta contable asignada.");
        if (accion == AccionBodega.RechazarFinanzas && resumen.AprobadasFinanzas > 0)
            throw new EscrituraChequeInvalidaException("Esta liquidación aún tiene facturas aprobadas por Finanzas. Finalízala como aprobada para continuar.");

        return accion switch
        {
            AccionBodega.FinalizarGerente when resumen.AprobadasGerente == 0 => new(1002, "RECHAZADA_GERENTE", "FINALIZAR_GERENTE_VB",
                comentario ?? "Todas las facturas fueron rechazadas por el gerente de logistica.", 0),
            AccionBodega.FinalizarGerente => new(1004, "EN_REVISION_FINANZAS", "FINALIZAR_GERENTE_VB",
                comentario ?? $"{resumen.AprobadasGerente} de {resumen.Total} factura(s) aprobada(s). Enviada a revision de finanzas.", resumen.MontoGerente),
            AccionBodega.RevertirGerente => new(1000, "REVISION_GERENTE", "REVERTIR_GERENTE_VB",
                "Rechazo revertido por gerente de logistica. Facturas restablecidas a pendiente para nueva revision.", null),
            AccionBodega.AprobarFinanzas => new(1005, "APROBADA_FINANZAS", "APROBAR_FINANZAS_VB",
                comentario ?? $"Liquidacion de viaticos bodega aprobada por finanzas. Monto aprobado: {resumen.MontoFinanzas:C2}.", resumen.MontoFinanzas),
            AccionBodega.RechazarFinanzas => new(1006, "RECHAZADA_FINANZAS", "RECHAZAR_FINANZAS_VB", comentario!, 0),
            _ => new(1004, "EN_REVISION_FINANZAS", "REVERTIR_FINANZAS_VB", "Rechazo revertido por finanzas. Liquidacion devuelta a revision financiera.", null)
        };
    }

    private async Task<int?> ValidarCuentaRevisionBodegaAsync(DbConnection conexion, DbTransaction tx, ExpedienteRevisionBodega expediente,
        DetalleRevisionBodega detalle, CancellationToken ct)
    {
        if (detalle.IdCuentaContable is not int cuenta)
        {
            if (detalle.IdDescripcionLiquidacion is not int descripcion)
                throw new EscrituraChequeInvalidaException("La factura no tiene un tipo de gasto configurado para resolver su nomenclatura.");
            var concepto = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
                SELECT nombre FROM finanzas.DescripcionLiquidacion WHERE idDescripcionLiquidacion=@Id AND estado=1;
                """, new { Id = descripcion }, tx, cancellationToken: ct))
                ?? throw new EscrituraChequeInvalidaException("El tipo de gasto de la factura no existe o se encuentra inactivo.");
            if (expediente.IdUbicacion is not > 0)
                throw new EscrituraChequeInvalidaException("El cheque activo no tiene una ubicación de Bodega configurada.");
            return await ResolverCuentaBodegaAsync(conexion, tx, await ReferenciasAsync(ct), expediente.IdUbicacion.Value, descripcion, concepto, ct);
        }
        if (expediente.IdUbicacion is not int ubicacion)
            return cuenta;
        var existe = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM finanzas.CuentaContable WHERE idCuentaContable=@Cuenta AND idUbicacion=@Ubicacion AND estado=1;
            """, new { Cuenta = cuenta, Ubicacion = ubicacion }, tx, cancellationToken: ct));
        if (existe == 0)
            throw new EscrituraChequeInvalidaException("La nomenclatura asignada al registrar la factura no pertenece a la bodega de esta liquidación o no está activa.");
        return cuenta;
    }

    private static Task<ExpedienteRevisionBodega?> LeerExpedienteBodegaAsync(DbConnection conexion, DbTransaction tx, int id, CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<ExpedienteRevisionBodega>(new CommandDefinition("""
            SELECT l.idEstadoActual,l.idCheque,l.idUbicacion FROM finanzas.Liquidacion l WITH (UPDLOCK,HOLDLOCK)
            INNER JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            WHERE l.idLiquidacion=@Id AND t.codigo='VIATICO_BODEGA';
            """, new { Id = id }, tx, cancellationToken: ct));

    private sealed record ExpedienteRevisionBodega(int? IdEstadoActual, int? IdCheque, int? IdUbicacion);
    private sealed record DetalleRevisionBodega(int? IdEstadoDetalle, int? IdDescripcionLiquidacion, int? IdCuentaContable, decimal Monto);
    private sealed record ResumenRevisionBodega(int Total, int PendientesGerente, int AprobadasGerente, int AprobadasFinanzas,
        int AprobadasSinCuenta, decimal MontoGerente, decimal MontoFinanzas);
    private sealed record DecisionBodega(int Estado, string Codigo, string Accion, string Comentario, decimal? Monto);
}
