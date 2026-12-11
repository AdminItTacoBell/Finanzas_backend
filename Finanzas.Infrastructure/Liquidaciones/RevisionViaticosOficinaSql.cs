using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class CapturaViaticosOficinaSql
{
    public async Task<RevisionExpedienteOficina?> DecidirAsync(int id, AccionOficina accion, DecisionViaticoOficina? solicitud,
        ContextoOperacion actor, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteParaRevisionAsync(conexion, tx, id, ct);
        if (expediente is null)
            return null;

        var ahora = DateTime.UtcNow;
        var revision = new RegistroExpedienteSql.DatosRevision(id, actor.UsuarioId!.Value, ahora, Normalizar(actor.IpOrigen, 50));
        var aviso = await AplicarDecisionAsync(conexion, tx, expediente, revision, accion, solicitud, ct);
        await tx.CommitAsync(ct);
        return new(aviso);
    }

    private async Task<AvisoRevisionOficina?> AplicarDecisionAsync(DbConnection conexion, DbTransaction tx, ExpedienteParaRevision expediente,
        RegistroExpedienteSql.DatosRevision revision, AccionOficina accion, DecisionViaticoOficina? solicitud, CancellationToken ct)
    {
        var comentario = Normalizar(solicitud?.Comentario, 300);
        if (accion == AccionOficina.FinalizarGerente)
        {
            ValidarEstado(expediente, 1001, "Solo se puede finalizar la revisión de liquidaciones en estado Enviada.");
            var cierre = await FinalizarGerenciaAsync(conexion, tx, revision, comentario, ct);
            await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, revision, "FINALIZAR_GERENTE", cierre.Estado, cierre.Descripcion, null, ct);
            return cierre.Rechazado ? new(expediente.IdUsuarioSolicitante, expediente.NumeroLiquidacion, true) : null;
        }

        var paso = accion switch
        {
            AccionOficina.Enviar => new PasoOficina(1050, 1001, "ENVIADA", "ENVIAR",
                "Solo se pueden enviar liquidaciones en estado Borrador.", "Liquidación enviada al gerente.", "Liquidación enviada al gerente de área para revisión."),
            AccionOficina.RevertirGerente => new PasoOficina(1002, 1001, "ENVIADA", "REVERTIR_GERENTE",
                "Solo se puede revertir un rechazo de gerente desde el estado Rechazada Gerente.", "Rechazo revertido por gerente.",
                "Rechazo revertido por gerente. Facturas restablecidas a pendiente para nueva revisión."),
            AccionOficina.AprobarFinanzas => new PasoOficina(1004, 1005, "APROBADA_FINANZAS", "APROBAR_FINANZAS",
                "Solo se pueden aprobar liquidaciones en estado En Revisión Finanzas.", "Liquidación aprobada por finanzas.",
                comentario ?? "Liquidación aprobada por finanzas."),
            AccionOficina.RechazarFinanzas => new PasoOficina(1004, 1006, "RECHAZADA_FINANZAS", "RECHAZAR_FINANZAS",
                "Solo se pueden rechazar liquidaciones en estado En Revisión Finanzas.", solicitud?.Comentario ?? "", comentario ?? ""),
            AccionOficina.RevertirFinanzas => new PasoOficina(1006, 1004, "EN_REVISION_FINANZAS", "REVERTIR_FINANZAS",
                "Solo se puede revertir un rechazo de finanzas desde el estado Rechazada Finanzas.",
                "Rechazo revertido por finanzas.", "Rechazo revertido por finanzas. Liquidación devuelta a revisión."),
            _ => throw new ArgumentOutOfRangeException(nameof(accion))
        };
        ValidarEstado(expediente, paso.Desde, paso.Error);
        if (accion == AccionOficina.Enviar && expediente.IdUsuarioSolicitante != revision.Usuario)
            throw new CapturaOficinaInvalidaException("Solo el solicitante puede enviar su propia liquidación.");
        if (accion == AccionOficina.RechazarFinanzas && comentario is null)
            throw new CapturaOficinaInvalidaException("Debes ingresar el motivo del rechazo.");
        if (accion == AccionOficina.AprobarFinanzas)
            await ValidarCuentasAprobadasAsync(conexion, tx, expediente, revision.Id, ct);
        if (accion == AccionOficina.RevertirGerente)
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=1100,motivoRechazo=NULL,montoAprobado=NULL,
                    modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;
                """, revision, tx, cancellationToken: ct));

        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET idEstadoActual=@Hasta,
                fechaEnvio=CASE WHEN @Enviar=1 THEN @Fecha ELSE fechaEnvio END,
                fechaAprobacion=CASE WHEN @Aprobar=1 THEN @Fecha ELSE fechaAprobacion END,
                modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,@Hasta,@Historial,@Usuario,@Fecha);
            """, new { revision.Id, revision.Usuario, revision.Fecha, paso.Hasta, paso.Historial,
                Enviar = accion == AccionOficina.Enviar, Aprobar = accion == AccionOficina.AprobarFinanzas }, tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, revision, paso.Accion, paso.CodigoEstado, paso.Descripcion, solicitud, ct);
        return null;
    }

    public async Task<RevisionExpedienteOficina?> RevisarDetalleAsync(int id, int idDetalle, RevisionDetalleOficina solicitud,
        ContextoOperacion actor, CancellationToken ct)
    {
        var estado = solicitud.EstadoDetalle.Trim().ToUpperInvariant();
        if (estado is not ("APROBADO" or "RECHAZADO"))
            throw new CapturaOficinaInvalidaException("El estado del detalle debe ser APROBADO o RECHAZADO.");
        var aprobado = estado == "APROBADO";
        var motivo = aprobado ? null : Normalizar(solicitud.MotivoRechazo, 255);
        if (!aprobado && motivo is null)
            throw new CapturaOficinaInvalidaException("Debes ingresar un motivo al rechazar una factura.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expediente = await LeerExpedienteParaRevisionAsync(conexion, tx, id, ct);
        if (expediente is null)
            return null;
        var gerencia = expediente.IdEstadoActual == 1001;
        if (expediente.IdEstadoActual is not (1001 or 1004))
            throw new CapturaOficinaInvalidaException("Solo se pueden revisar facturas de liquidaciones en estado Enviada o En Revisión de Finanzas.");

        var detalle = await conexion.QuerySingleOrDefaultAsync<DetalleParaRevision>(new CommandDefinition("""
            SELECT d.idLiquidacionDetalle,d.idDescripcionLiquidacion,d.idCuentaContable,f.numeroFactura
            FROM finanzas.LiquidacionDetalle d LEFT JOIN finanzas.FacturaSat f ON f.idFacturaSat=d.idFacturaSat
            WHERE d.idLiquidacion=@Id AND d.idLiquidacionDetalle=@IdDetalle;
            """, new { Id = id, IdDetalle = idDetalle }, tx, cancellationToken: ct));
        if (detalle is null)
            return null;
        var cuenta = !gerencia && aprobado
            ? await ValidarCuentaAsync(conexion, tx, expediente, detalle, ct) : detalle.IdCuentaContable;
        var revision = new RegistroExpedienteSql.DatosRevision(id, actor.UsuarioId!.Value, DateTime.UtcNow, Normalizar(actor.IpOrigen, 50));
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.LiquidacionDetalle SET idEstadoDetalle=@IdEstado,motivoRechazo=@Motivo,
                montoAprobado=CASE WHEN @Aprobado=1 THEN monto ELSE 0 END,idCuentaContable=@Cuenta,
                modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacionDetalle=@IdDetalle;

            INSERT finanzas.LiquidacionAuditoria (idLiquidacion,tablaAfectada,idRegistroAfectado,accion,estadoActual,descripcion,usuarioAccion,fechaAccion,ipOrigen,detalleJson)
            SELECT d.idLiquidacion,'LiquidacionDetalle',CONVERT(varchar(20),d.idLiquidacionDetalle),@Accion,
                (SELECT d.idLiquidacionDetalle,d.idLiquidacion,d.idDescripcionLiquidacion,d.idCuentaContable,d.idFacturaSat,d.idDocumentoNoFiscal,
                    d.idDepartamento,d.fechaGasto,d.concepto,d.descripcion,d.monto,d.montoAprobado,d.idEstadoDetalle,d.motivoRechazo,
                    d.numeroPlaca,d.kilometraje,d.nombreLiquidador,d.creadoPor,d.fechaCreado,d.modificadoPor,d.fechaModificado,
                    @Estado AS estadoDetalle FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER),
                @Descripcion,@Usuario,@Fecha,@IpOrigen,@Solicitud
            FROM finanzas.LiquidacionDetalle d WHERE d.idLiquidacionDetalle=@IdDetalle;
            """, new { IdDetalle = idDetalle, IdEstado = aprobado ? 1105 : 1106, Motivo = motivo, Aprobado = aprobado,
                Cuenta = cuenta, revision.Usuario, revision.Fecha, revision.IpOrigen, Estado = estado,
                Accion = aprobado ? "APROBAR_DETALLE" : "RECHAZAR_DETALLE",
                Descripcion = $"Detalle {estado.ToLowerInvariant()} por {(gerencia ? "gerente" : "finanzas")}.",
                Solicitud = JsonSerializer.Serialize(solicitud, RegistroExpedienteSql.JsonAuditoria) }, tx, cancellationToken: ct));

        var rechazoGerente = false;
        if (gerencia && !await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id AND idEstadoDetalle=1100)
                THEN 1 ELSE 0 END AS bit);
            """, revision, tx, cancellationToken: ct)))
        {
            rechazoGerente = (await FinalizarGerenciaAsync(conexion, tx, revision, null, ct)).Rechazado;
        }
        await tx.CommitAsync(ct);
        var aviso = aprobado ? null : new AvisoRevisionOficina(expediente.IdUsuarioSolicitante, expediente.NumeroLiquidacion,
            rechazoGerente, true, detalle.NumeroFactura, motivo);
        return new(aviso);
    }

    private async Task ValidarCuentasAprobadasAsync(DbConnection conexion, DbTransaction tx, ExpedienteParaRevision expediente, int id, CancellationToken ct)
    {
        if (expediente.IdUbicacion is null)
            throw new CapturaOficinaInvalidaException("La liquidación no tiene una ubicación configurada.");
        var detalles = (await conexion.QueryAsync<DetalleParaRevision>(new CommandDefinition("""
            SELECT idLiquidacionDetalle,idDescripcionLiquidacion,idCuentaContable,CAST(NULL AS varchar(255)) AS numeroFactura
            FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id AND idEstadoDetalle=1105;
            """, new { Id = id }, tx, cancellationToken: ct))).AsList();
        if (detalles.Count == 0)
            throw new CapturaOficinaInvalidaException("La liquidación no tiene documentos aprobados para confirmar en finanzas.");
        foreach (var detalle in detalles)
        {
            var cuenta = await ValidarCuentaAsync(conexion, tx, expediente, detalle, ct);
            if (detalle.IdCuentaContable is null)
                await conexion.ExecuteAsync(new CommandDefinition("""
                    UPDATE finanzas.LiquidacionDetalle SET idCuentaContable=@Cuenta WHERE idLiquidacionDetalle=@IdDetalle;
                    """, new { Cuenta = cuenta, IdDetalle = detalle.IdLiquidacionDetalle }, tx, cancellationToken: ct));
        }
    }

    private async Task<int> ValidarCuentaAsync(DbConnection conexion, DbTransaction tx, ExpedienteParaRevision expediente,
        DetalleParaRevision detalle, CancellationToken ct)
    {
        if (expediente.IdUbicacion is not int ubicacion)
            throw new CapturaOficinaInvalidaException("La liquidación no tiene una ubicación configurada.");
        if (detalle.IdCuentaContable is not int cuenta)
        {
            if (detalle.IdDescripcionLiquidacion is not int idGasto)
                throw new CapturaOficinaInvalidaException("El registro histórico no tiene tipo de gasto para resolver su nomenclatura.");
            var refs = await erp.GetAsync<Referencias>(FormattableString.Invariant(
                $"api/internal/finanzas/viaticos-oficina/captura?idUsuario={expediente.IdUsuarioSolicitante}&idUbicacion={ubicacion}"), ct)
                ?? throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del solicitante.");
            if (refs.IdUnidadOrganizacional is not int unidad)
                throw new CapturaOficinaInvalidaException("El usuario solicitante no tiene un área organizacional configurada para resolver la cuenta contable de Oficina.");
            var cuentas = await LeerCuentasAsync(conexion, tx, null, ubicacion, unidad, [idGasto], ct);
            return cuentas[idGasto];
        }

        var existe = await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM finanzas.CuentaContable
                WHERE idCuentaContable=@Cuenta AND idUbicacion=@Ubicacion AND tipo='OFICINA' AND estado=1) THEN 1 ELSE 0 END AS bit);
            """, new { Cuenta = cuenta, Ubicacion = ubicacion }, tx, cancellationToken: ct));
        if (!existe)
            throw new CapturaOficinaInvalidaException("La cuenta contable no pertenece a la ubicación de Oficina o está inactiva.");
        return cuenta;
    }

    private static async Task<CierreGerenciaOficina> FinalizarGerenciaAsync(DbConnection conexion, DbTransaction tx, RegistroExpedienteSql.DatosRevision revision,
        string? comentario, CancellationToken ct)
    {
        var resumen = await conexion.QuerySingleAsync<ConteoRevision>(new CommandDefinition("""
            SELECT COUNT(*) AS total,COUNT(CASE WHEN idEstadoDetalle=1100 THEN 1 END) AS pendientes,
                COUNT(CASE WHEN idEstadoDetalle=1105 THEN 1 END) AS aprobados,
                COALESCE(SUM(CASE WHEN idEstadoDetalle=1105 THEN monto END),0) AS montoAprobado
            FROM finanzas.LiquidacionDetalle WHERE idLiquidacion=@Id;
            """, revision, tx, cancellationToken: ct));
        if (resumen.Pendientes > 0)
            throw new CapturaOficinaInvalidaException(
                $"Aún hay {resumen.Pendientes} factura(s) pendiente(s) de revisión. Debes aprobar o rechazar todas antes de finalizar.");
        var rechazado = resumen.Aprobados == 0;
        var descripcion = rechazado ? "Todas las facturas fueron rechazadas por el gerente."
            : $"{resumen.Aprobados} de {resumen.Total} factura(s) aprobada(s). Pasando a revisión de finanzas.";
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET idUsuarioAprobador=@Usuario,idEstadoActual=@Estado,montoAprobado=@Monto,
                fechaAprobacion=CASE WHEN @Rechazado=1 THEN fechaAprobacion ELSE @Fecha END,
                modificadoPor=@Usuario,fechaModificado=@Fecha WHERE idLiquidacion=@Id;

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,CASE WHEN @Rechazado=1 THEN 1002 ELSE 1003 END,@Comentario,@Usuario,@Fecha);
            IF @Rechazado=0
                INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
                VALUES (@Id,1004,'Liquidacion enviada automaticamente a revision de finanzas.',@Usuario,@Fecha);
            """, new { revision.Id, revision.Usuario, revision.Fecha, Estado = rechazado ? 1002 : 1004,
                Monto = resumen.MontoAprobado, Rechazado = rechazado, Comentario = comentario ?? descripcion }, tx, cancellationToken: ct));
        return new(rechazado, rechazado ? "RECHAZADA_GERENTE" : "EN_REVISION_FINANZAS", descripcion);
    }

    private static Task<ExpedienteParaRevision?> LeerExpedienteParaRevisionAsync(DbConnection conexion, DbTransaction tx, int id,
        CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<ExpedienteParaRevision>(new CommandDefinition("""
            SELECT l.idEstadoActual,l.idUsuarioSolicitante,l.idUbicacion,l.numeroLiquidacion
            FROM finanzas.Liquidacion l WITH (UPDLOCK,HOLDLOCK)
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
            WHERE l.idLiquidacion=@Id AND t.codigo IN ('VIATICO_OFICINA','VIATICO_EMPLEADO','CAJA_CHICA_CAR');
            """, new { Id = id }, tx, cancellationToken: ct));

    private static void ValidarEstado(ExpedienteParaRevision expediente, int estado, string mensaje)
    {
        if (expediente.IdEstadoActual != estado)
            throw new CapturaOficinaInvalidaException(mensaje);
    }

    private sealed record ExpedienteParaRevision(int? IdEstadoActual, int IdUsuarioSolicitante, int? IdUbicacion, string NumeroLiquidacion);
    private sealed record DetalleParaRevision(int IdLiquidacionDetalle, int? IdDescripcionLiquidacion, int? IdCuentaContable, string? NumeroFactura);
    private sealed record ConteoRevision(int Total, int Pendientes, int Aprobados, decimal MontoAprobado);
    private sealed record CierreGerenciaOficina(bool Rechazado, string Estado, string Descripcion);
    private sealed record PasoOficina(int Desde, int Hasta, string CodigoEstado, string Accion, string Error, string Descripcion, string Historial);
}
