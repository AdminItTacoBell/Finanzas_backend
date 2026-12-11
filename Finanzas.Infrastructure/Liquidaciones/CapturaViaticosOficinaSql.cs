using System.Data;
using System.Data.Common;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Finanzas.Infrastructure.Integrations.Erp;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class CapturaViaticosOficinaSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp) : ICapturaViaticosOficina, IRevisionViaticosOficina
{
    public Task<CapturaOficinaRegistrada> RegistrarFacturasAsync(CapturaFacturasOficina solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.Facturas is not { Count: > 0 } facturas)
            throw new CapturaOficinaInvalidaException("Debes seleccionar al menos una factura para la liquidación.");
        var ids = facturas.Select(x => x.IdFacturaSat).Distinct().Order().ToArray();
        if (ids.Length != facturas.Count)
            throw new CapturaOficinaInvalidaException("No puedes incluir la misma factura más de una vez en el mismo envío.");
        if (facturas.Any(x => string.IsNullOrWhiteSpace(x.Concepto)))
            throw new CapturaOficinaInvalidaException("Todas las facturas deben incluir un concepto del gasto.");
        if (facturas.Any(x => x.Concepto.Trim().Length > 250))
            throw new CapturaOficinaInvalidaException("El concepto del gasto no puede superar los 250 caracteres.");
        if (facturas.Any(x => x.IdDescripcionLiquidacion is null))
            throw new CapturaOficinaInvalidaException("Todas las facturas deben tener un tipo de gasto seleccionado.");

        return RegistrarAsync(solicitud.IdUbicacion, solicitud.Observaciones,
            facturas.Select(x => x.IdDescripcionLiquidacion!.Value), contexto, async (conexion, tx, _) =>
            {
                var disponibles = await RegistroExpedienteSql.LeerFacturasAsync(conexion, tx, ids, ct);
                return facturas.Select(x => new GastoOficina(x.IdDescripcionLiquidacion!.Value, x.Concepto.Trim(),
                    disponibles[x.IdFacturaSat].MontoTotal, disponibles[x.IdFacturaSat].FechaEmision, x.IdFacturaSat, null, x)).ToArray();
            }, ct);
    }

    public Task<CapturaOficinaRegistrada> RegistrarRecibosAsync(CapturaRecibosOficina solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.Recibos is not { Count: > 0 } recibos)
            throw new CapturaOficinaInvalidaException("Debes ingresar al menos un documento no fiscal.");
        if (recibos.Any(x => x.MontoTotal <= 0 || x.MontoTotal >= 150))
            throw new CapturaOficinaInvalidaException("El monto de cada documento no fiscal debe ser mayor a Q0.00 y menor a Q150.00.");
        if (recibos.Any(x => x.IdDescripcionLiquidacion is null))
            throw new CapturaOficinaInvalidaException("Todos los documentos deben tener un tipo de gasto seleccionado.");
        if (recibos.Any(x => x.ConceptoDocumento?.Trim().Length > 250))
            throw new CapturaOficinaInvalidaException("El concepto del gasto no puede superar los 250 caracteres.");

        return RegistrarAsync(solicitud.IdUbicacion, solicitud.Observaciones,
            recibos.Select(x => x.IdDescripcionLiquidacion!.Value), contexto, async (conexion, tx, referencias) =>
            {
                var ids = recibos.Select(x => x.IdTipoDocumentoNoFiscal).Distinct().ToArray();
                var tipos = (await conexion.QueryAsync<TipoDocumento>(new CommandDefinition("""
                    SELECT idTipoDocumentoNoFiscal,codigo FROM finanzas.TipoDocumentoNoFiscal WHERE idTipoDocumentoNoFiscal IN @Ids;
                    """, new { Ids = ids }, tx, cancellationToken: ct))).ToDictionary(x => x.IdTipoDocumentoNoFiscal);
                if (tipos.Count != ids.Length)
                    throw new CapturaOficinaInvalidaException("Uno o más tipos de documento no fiscal seleccionados no existen.");

                return recibos.Select(x => new GastoOficina(x.IdDescripcionLiquidacion!.Value,
                    Normalizar(x.ConceptoDocumento, 250) ?? "Documento No Fiscal", x.MontoTotal,
                    x.FechaEmision.ToDateTime(TimeOnly.MinValue), null,
                    new DocumentoNoFiscal(x.IdTipoDocumentoNoFiscal, tipos[x.IdTipoDocumentoNoFiscal].Codigo,
                        Normalizar(x.DpiProveedor, 13), Normalizar(x.NoDeposito, 10), Normalizar(x.ConceptoDocumento, 255),
                        Normalizar(referencias.NombreUsuario, 150)), x)).ToArray();
            }, ct);
    }

    private async Task<CapturaOficinaRegistrada> RegistrarAsync(int idUbicacion, string? observaciones, IEnumerable<int> idsGasto,
        ContextoOperacion contexto, Func<DbConnection, DbTransaction, Referencias, Task<GastoOficina[]>> preparar, CancellationToken ct)
    {
        var idUsuario = contexto.UsuarioId ?? throw new UnauthorizedAccessException("La sesión no identifica al usuario.");
        if (idUbicacion <= 0)
            throw new CapturaOficinaInvalidaException("La ubicación operativa seleccionada no existe o no está activa.");
        var referencias = await erp.GetAsync<Referencias>(
            FormattableString.Invariant($"api/internal/finanzas/viaticos-oficina/captura?idUsuario={idUsuario}&idUbicacion={idUbicacion}"), ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió las referencias para capturar el viático.");
        if (!referencias.UbicacionActiva)
            throw new CapturaOficinaInvalidaException("La ubicación operativa seleccionada no existe o no está activa.");
        if (referencias.IdUnidadOrganizacional is not int unidad)
            throw new CapturaOficinaInvalidaException("El usuario solicitante no tiene un área organizacional configurada para resolver la cuenta contable de Oficina.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var tipo = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT TOP(1) idTipoLiquidacion FROM finanzas.TipoLiquidacion
            WHERE estado=1 AND codigo IN ('VIATICO_OFICINA','VIATICO_EMPLEADO','CAJA_CHICA_CAR')
            ORDER BY CASE codigo WHEN 'VIATICO_OFICINA' THEN 0 WHEN 'VIATICO_EMPLEADO' THEN 1 ELSE 2 END,idTipoLiquidacion;
            """, transaction: tx, cancellationToken: ct))
            ?? throw new CapturaOficinaInvalidaException("No existe un tipo de liquidación activo para Viáticos Oficina.");
        var cuentas = await LeerCuentasAsync(conexion, tx, tipo, idUbicacion, unidad, idsGasto.Distinct().ToArray(), ct);
        var gastos = await preparar(conexion, tx, referencias);
        var fecha = DateTime.UtcNow;
        var captura = new DatosCaptura(tipo, idUbicacion, idUsuario, fecha, Normalizar(observaciones, 500), Normalizar(contexto.IpOrigen, 50));
        var creadas = new List<ExpedienteOficinaRegistrado>(gastos.Length);
        foreach (var gasto in gastos)
            creadas.Add(await GuardarGastoAsync(conexion, tx, captura, gasto, cuentas[gasto.IdDescripcion], ct));
        await tx.CommitAsync(ct);
        return new(creadas.Count, creadas.Count, creadas.Sum(x => x.MontoTotal), fecha, creadas);
    }

    private static async Task<Dictionary<int, int>> LeerCuentasAsync(DbConnection conexion, DbTransaction tx, int? tipo, int ubicacion,
        int unidad, int[] ids, CancellationToken ct)
    {
        var opciones = await conexion.QueryAsync<CuentaPorGasto>(new CommandDefinition("""
            SELECT DISTINCT d.idDescripcionLiquidacion,d.nombre,c.idCuentaContable
            FROM finanzas.DescripcionLiquidacion d
            LEFT JOIN finanzas.TipoGastoCuentaContable t ON t.idDescripcionLiquidacion=d.idDescripcionLiquidacion AND t.idUnidadOrganizacional=@Unidad
            LEFT JOIN finanzas.CuentaContable c ON c.idCuentaContable=t.idCuentaContable AND c.idUbicacion=@Ubicacion
                AND c.estado=1 AND c.tipo='OFICINA'
            WHERE (@Tipo IS NULL OR d.idTipoLiquidacion=@Tipo) AND d.estado=1 AND d.idDescripcionLiquidacion IN @Ids;
            """, new { Tipo = tipo, Ubicacion = ubicacion, Unidad = unidad, Ids = ids }, tx, cancellationToken: ct));
        var grupos = opciones.GroupBy(x => x.IdDescripcionLiquidacion).ToArray();
        if (grupos.Length != ids.Length)
            throw new CapturaOficinaInvalidaException("Uno o más tipos de gasto seleccionados no son válidos para Viáticos Oficina.");
        var cuentas = new Dictionary<int, int>();
        foreach (var grupo in grupos)
        {
            var vinculadas = grupo.Select(x => x.IdCuentaContable).OfType<int>().ToArray();
            var nombre = grupo.First().Nombre;
            if (vinculadas.Length != 1)
                throw new CapturaOficinaInvalidaException(vinculadas.Length == 0
                    ? $"No existe una cuenta contable de Oficina configurada para el tipo de gasto '{nombre}', el área organizacional del solicitante y la ubicación seleccionada."
                    : $"Existe más de una cuenta contable de Oficina para el tipo de gasto '{nombre}', el área organizacional del solicitante y la ubicación seleccionada.");
            cuentas.Add(grupo.Key, vinculadas[0]);
        }
        return cuentas;
    }

    private static async Task<ExpedienteOficinaRegistrado> GuardarGastoAsync(DbConnection conexion, DbTransaction tx, DatosCaptura captura,
        GastoOficina gasto, int cuenta, CancellationToken ct)
    {
        int? idDocumento = null;
        if (gasto.Documento is { } documento)
        {
            idDocumento = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT finanzas.DocumentoNoFiscal (idTipoDocumentoNoFiscal,numeroDocumento,fechaEmision,montoTotal,dpiProveedor,
                    noDeposito,nombreLiquida,concepto,idTipoLiquidacion,estadoInterno,creadoPor,fechaCreado)
                OUTPUT INSERTED.idDocumentoNoFiscal
                VALUES (@IdTipo,@Temporal,@FechaGasto,@Monto,@DpiProveedor,@NoDeposito,@NombreLiquida,@Concepto,@TipoLiquidacion,1,@Usuario,@Fecha);
                """, new { documento.IdTipo, Temporal = $"TMP-{Guid.NewGuid():N}", gasto.FechaGasto, gasto.Monto,
                    documento.DpiProveedor, documento.NoDeposito, documento.NombreLiquida, documento.Concepto,
                    captura.TipoLiquidacion, captura.Usuario, captura.Fecha }, tx, cancellationToken: ct));
            var folio = FormattableString.Invariant($"{documento.Codigo}-{gasto.FechaGasto.Year}-{idDocumento:D5}");
            await conexion.ExecuteAsync(new CommandDefinition("""
                UPDATE finanzas.DocumentoNoFiscal SET numeroDocumento=@Folio WHERE idDocumentoNoFiscal=@IdDocumento;
                """, new { Folio = folio, IdDocumento = idDocumento }, tx, cancellationToken: ct));
        }

        var idLiquidacion = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.Liquidacion (idTipoLiquidacion,idUbicacion,idUsuarioSolicitante,numeroLiquidacion,fechaLiquidacion,
                montoTotal,idEstadoActual,observaciones,fechaEnvio,creadoPor,fechaCreado)
            VALUES (@TipoLiquidacion,@Ubicacion,@Usuario,@Temporal,CONVERT(date,@Fecha),@Monto,1001,@Observaciones,@Fecha,@Usuario,@Fecha);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { captura.TipoLiquidacion, captura.Ubicacion, captura.Usuario, Temporal = $"TMP-VO-{Guid.NewGuid():N}",
                captura.Fecha, gasto.Monto, captura.Observaciones }, tx, cancellationToken: ct));
        var numero = FormattableString.Invariant($"VO-{captura.Fecha.Year}-{idLiquidacion:D6}");
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET numeroLiquidacion=@Numero WHERE idLiquidacion=@IdLiquidacion;

            INSERT finanzas.LiquidacionDetalle (idLiquidacion,idDescripcionLiquidacion,idCuentaContable,idFacturaSat,
                idDocumentoNoFiscal,fechaGasto,concepto,monto,idEstadoDetalle,creadoPor,fechaCreado)
            VALUES (@IdLiquidacion,@IdDescripcion,@Cuenta,@IdFactura,@IdDocumento,@FechaGasto,@Concepto,@Monto,1100,@Usuario,@Fecha);

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@IdLiquidacion,1001,
                CASE WHEN @IdDocumento IS NULL THEN 'Viatico de oficina enviado automaticamente al jefe inmediato para revision.'
                    ELSE 'Viatico de oficina con documento no fiscal enviado automaticamente al jefe inmediato para revision.' END,
                @Usuario,@Fecha);
            """, new { Numero = numero, IdLiquidacion = idLiquidacion, gasto.IdDescripcion, Cuenta = cuenta,
                gasto.IdFactura, IdDocumento = idDocumento, gasto.FechaGasto, gasto.Concepto, gasto.Monto, captura.Usuario, captura.Fecha },
            tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, new(idLiquidacion, captura.Usuario, captura.Fecha, captura.IpOrigen),
            idDocumento.HasValue ? "CREAR_VIATICO_OFICINA_RECIBO" : "CREAR_VIATICO_OFICINA", "ENVIADA",
            idDocumento.HasValue ? "Viatico de oficina con documento no fiscal creado y enviado automaticamente a revision."
                : "Viatico de oficina creado y enviado automaticamente a revision.", gasto.Solicitud, ct);
        return new(idLiquidacion, numero, "ENVIADA", gasto.Monto, captura.Fecha);
    }

    private static string? Normalizar(string? valor, int maximo)
    {
        var limpio = valor?.Trim();
        return string.IsNullOrEmpty(limpio) ? null : limpio[..Math.Min(limpio.Length, maximo)];
    }

    private sealed record Referencias(string? NombreUsuario, int? IdUnidadOrganizacional, bool UbicacionActiva);
    private sealed record CuentaPorGasto(int IdDescripcionLiquidacion, string Nombre, int? IdCuentaContable);
    private sealed record TipoDocumento(int IdTipoDocumentoNoFiscal, string Codigo);
    private sealed record DocumentoNoFiscal(int IdTipo, string Codigo, string? DpiProveedor, string? NoDeposito, string? Concepto,
        string? NombreLiquida);
    private sealed record GastoOficina(int IdDescripcion, string Concepto, decimal Monto, DateTime FechaGasto, int? IdFactura,
        DocumentoNoFiscal? Documento, object Solicitud);
    private sealed record DatosCaptura(int TipoLiquidacion, int Ubicacion, int Usuario, DateTime Fecha, string? Observaciones, string? IpOrigen);
}
