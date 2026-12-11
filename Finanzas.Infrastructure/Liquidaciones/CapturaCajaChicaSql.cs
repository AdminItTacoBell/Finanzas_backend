using System.Data;
using System.Data.Common;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    private const decimal SobregiroMaximoCaja = 100m;

    public async Task<ContextoCapturaCaja> ContextoCapturaCajaAsync(int usuario, int? pais, bool revisor, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct, usuario);
        var departamentoPais = referencias.Departamento.ToDictionary(x => x.IdDepartamento, x => x.IdPais);
        var municipios = referencias.Municipio.ToDictionary(x => x.IdMunicipio, x => x.IdDepartamento);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT TOP(1) idTipoLiquidacion,nombre,codigo FROM finanzas.TipoLiquidacion WHERE codigo='CAJA_CHICA_RESTAURANTE' AND estado=1;
            SELECT idTipoDocumentoNoFiscal AS value,nombre AS label FROM finanzas.TipoDocumentoNoFiscal WHERE estado=1 ORDER BY nombre;
            SELECT DISTINCT idUbicacion FROM finanzas.Cheque WHERE idUsuarioAsignado=@Usuario AND idUbicacion IS NOT NULL;
            """, new { Usuario = usuario }, cancellationToken: ct));
        var tipo = await resultados.ReadSingleOrDefaultAsync<TipoLiquidacion>()
            ?? throw new EscrituraChequeInvalidaException("No existe un tipo de liquidación activo para Caja Chica Restaurante.");
        var documentos = (await resultados.ReadAsync<OpcionCheque<int>>()).AsList();
        var permitidas = (await resultados.ReadAsync<int>()).Concat(referencias.UbicacionesPermitidas)
            .Concat(referencias.UbicacionesRestauranteAsignadas ?? []).ToHashSet();
        var ubicaciones = referencias.Ubicacion.Where(x => x.Estado == 1 && x.IdTipoUbicacion == 1
            && (revisor || permitidas.Contains(x.IdUbicacion)) && municipios.TryGetValue(x.IdMunicipio, out var departamento)
            && departamentoPais.TryGetValue(departamento, out var idPais) && (pais is null || idPais == pais)).ToArray();
        var opciones = ubicaciones.Select(x => new OpcionCheque<int>(x.IdUbicacion,
            int.TryParse(x.CodigoUbicacion, out var codigo) ? $"TB{codigo:00} - {x.Nombre}" : $"{x.CodigoUbicacion} - {x.Nombre}")).ToArray();
        if (ubicaciones.Length == 0)
            return new(tipo.IdTipoLiquidacion, tipo.Codigo, tipo.Nombre, documentos, opciones, [], [], []);

        var nombres = ubicaciones.ToDictionary(x => x.IdUbicacion, x => x.Nombre);
        var bancos = referencias.Banco.ToDictionary(x => x.IdBanco, x => x.Nombre);
        using var datos = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT idCheque,idUbicacion,numeroCheque,montoCheque,saldoActual,fechaAsignacion,fechaVencimiento,idBanco,idEstado
            FROM finanzas.Cheque WHERE idTipoLiquidacion=@Tipo AND idUbicacion IN @Ubicaciones AND idEstado IN (1200,1201)
            ORDER BY idUbicacion,fechaAsignacion DESC,idCheque DESC;

            SELECT idCuentaContable,idUbicacion,numeroCuenta,descripcionCuenta,CONCAT(descripcionCuenta,' - ',numeroCuenta) AS label
            FROM finanzas.CuentaContable WHERE estado=1 AND tipo='CAJA_CHICA' AND idUbicacion IN @Ubicaciones
            ORDER BY idUbicacion,numeroCuenta;
            """, new { Tipo = tipo.IdTipoLiquidacion, Ubicaciones = nombres.Keys.ToArray() }, cancellationToken: ct));
        var cheques = (await datos.ReadAsync<FondoCaja>()).Select(x => new ChequeCapturaCaja(x.IdCheque, x.IdUbicacion,
            x.NumeroCheque, x.MontoCheque, x.SaldoActual, x.FechaAsignacion, x.FechaVencimiento,
            x.IdBanco is int banco ? bancos.GetValueOrDefault(banco) : null, nombres[x.IdUbicacion],
            x.IdEstado == EstadoChequeEnUso ? "EN_USO" : "ASIGNADO")).ToArray();
        return new(tipo.IdTipoLiquidacion, tipo.Codigo, tipo.Nombre, documentos, opciones, [], cheques,
            (await datos.ReadAsync<CuentaCapturaCaja>()).AsList());
    }

    public Task<CajaChicaRegistrada> RegistrarFacturaCajaAsync(CapturaFacturasCaja solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.Facturas is not { Count: > 0 })
            throw new EscrituraChequeInvalidaException("Debes seleccionar una factura para la liquidación.");
        if (solicitud.Facturas.Count > 1)
            throw new EscrituraChequeInvalidaException("Caja chica restaurante solo permite registrar una factura por liquidación.");
        var factura = solicitud.Facturas[0];
        if (string.IsNullOrWhiteSpace(factura.Concepto))
            throw new EscrituraChequeInvalidaException("Todas las facturas deben incluir un concepto del gasto.");
        if (factura.Concepto.Trim().Length > 250)
            throw new EscrituraChequeInvalidaException("El concepto del gasto no puede superar los 250 caracteres.");
        return RegistrarCajaAsync(solicitud.IdUbicacion, factura, null, solicitud, contexto, ct);
    }

    public Task<CajaChicaRegistrada> RegistrarReciboCajaAsync(CapturaRecibosCaja solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.Recibos is not { Count: > 0 })
            throw new EscrituraChequeInvalidaException("Debes ingresar al menos un documento no fiscal.");
        if (solicitud.Recibos.Count > 1)
            throw new EscrituraChequeInvalidaException("Caja chica restaurante solo permite registrar un recibo por liquidación.");
        var recibo = solicitud.Recibos[0];
        if (recibo.MontoTotal is <= 0 or >= 150)
            throw new EscrituraChequeInvalidaException("El monto del documento no fiscal debe ser mayor a Q0.00 y menor a Q150.00.");
        return RegistrarCajaAsync(solicitud.IdUbicacion, null, recibo, solicitud, contexto, ct);
    }

    private async Task<CajaChicaRegistrada> RegistrarCajaAsync(int ubicacion, FacturaCapturaCaja? factura, ReciboCapturaCaja? recibo,
        object solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        var usuario = contexto.UsuarioId ?? throw new UnauthorizedAccessException("La sesión no identifica al usuario.");
        var referencias = await ReferenciasAsync(ct);
        if (!referencias.Ubicacion.Any(x => x.IdUbicacion == ubicacion && x.Estado == 1))
            throw new EscrituraChequeInvalidaException("La ubicación seleccionada no existe o no está activa.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var tipo = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT TOP(1) idTipoLiquidacion FROM finanzas.TipoLiquidacion WHERE codigo='CAJA_CHICA_RESTAURANTE' AND estado=1;
            """, transaction: tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("No existe un tipo de liquidación activo para Caja Chica Restaurante.");
        var fondo = await conexion.QuerySingleOrDefaultAsync<FondoCaja>(new CommandDefinition("""
            SELECT TOP(1) idCheque,idUbicacion,numeroCheque,montoCheque,saldoActual,fechaAsignacion,fechaVencimiento,idBanco,idEstado
            FROM finanzas.Cheque WITH (UPDLOCK,HOLDLOCK) WHERE idTipoLiquidacion=@Tipo AND idUbicacion=@Ubicacion AND idEstado IN (1200,1201)
            ORDER BY idEstado DESC,fechaAsignacion DESC,idCheque DESC;
            """, new { Tipo = tipo, Ubicacion = ubicacion }, tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("La ubicación seleccionada no tiene un cheque activo asignado.");
        var registrado = DateTime.UtcNow;
        DateTime fechaGasto;
        decimal monto;
        string concepto;
        if (factura is not null)
        {
            var documento = (await RegistroExpedienteSql.LeerFacturasAsync(conexion, tx, [factura.IdFacturaSat], ct))[factura.IdFacturaSat];
            fechaGasto = documento.FechaEmision.Date;
            monto = documento.MontoTotal;
            concepto = factura.Concepto.Trim();
        }
        else
        {
            fechaGasto = recibo!.FechaEmision.ToDateTime(TimeOnly.MinValue);
            monto = recibo.MontoTotal;
            concepto = string.IsNullOrWhiteSpace(recibo.ConceptoDocumento) ? "Documento No Fiscal" : Limitar(recibo.ConceptoDocumento.Trim(), 250)!;
        }
        ValidarQuincenaCaja(fechaGasto, registrado.AddHours(-6).Date);
        var saldo = fondo.SaldoActual - monto;
        if (saldo < -SobregiroMaximoCaja)
            throw new EscrituraChequeInvalidaException($"El fondo de caja chica solo permite un sobregiro máximo de Q{SobregiroMaximoCaja:N2}.");

        var nombre = referencias.Usuario.FirstOrDefault(x => x.IdUsuario == usuario)?.Nombre;
        int? idRecibo = recibo is null ? null : await GuardarReciboCajaAsync(conexion, tx, recibo, tipo, usuario, nombre, registrado, ct);
        var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.Liquidacion (idTipoLiquidacion,idCheque,idUbicacion,idUsuarioSolicitante,numeroLiquidacion,
                fechaLiquidacion,montoTotal,idEstadoActual,creadoPor,fechaCreado)
            VALUES (@Tipo,@Fondo,@Ubicacion,@Usuario,@Temporal,CONVERT(date,@Ahora),@Monto,1000,@Usuario,@Ahora);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { Tipo = tipo, Fondo = fondo.IdCheque, Ubicacion = ubicacion, Usuario = usuario,
                Temporal = $"TMP-CCHR-{Guid.NewGuid():N}", Monto = monto, Ahora = registrado }, tx, cancellationToken: ct));
        var numero = FormattableString.Invariant($"CCHR-{registrado.Year}-{id:D6}");
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET numeroLiquidacion=@Numero WHERE idLiquidacion=@Id;

            INSERT finanzas.LiquidacionDetalle (idLiquidacion,idFacturaSat,idDocumentoNoFiscal,fechaGasto,concepto,monto,idEstadoDetalle,creadoPor,fechaCreado)
            VALUES (@Id,@IdFactura,@IdRecibo,@FechaGasto,@Concepto,@Monto,1100,@Usuario,@Ahora);

            UPDATE finanzas.Cheque SET saldoActual=@Saldo,idEstado=1201,modificadoPor=@Usuario,fechaModificado=@Ahora WHERE idCheque=@Fondo;

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,1000,CASE WHEN @IdRecibo IS NULL THEN 'Liquidacion de caja chica creada. Pendiente de revision por gerente.'
                ELSE 'Liquidacion de caja chica con documento no fiscal creada. Pendiente de revision por gerente.' END,@Usuario,@Ahora);
            """, new { Id = id, Numero = numero, IdFactura = factura?.IdFacturaSat, IdRecibo = idRecibo, FechaGasto = fechaGasto,
                Concepto = concepto, Monto = monto, Usuario = usuario, Ahora = registrado, Saldo = saldo, Fondo = fondo.IdCheque }, tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, new(id, usuario, registrado, Limitar(contexto.IpOrigen, 50)),
            recibo is null ? "CREAR_CAJA_CHICA" : "CREAR_CAJA_CHICA_DOCUMENTO_NO_FISCAL", "REVISION_GERENTE",
            recibo is null ? "Liquidacion de caja chica restaurante creada." : "Liquidacion de caja chica restaurante con documento no fiscal creada.",
            solicitud, ct);
        await tx.CommitAsync(ct);
        return new(id, numero, fondo.IdCheque, fondo.NumeroCheque, saldo, "REVISION_GERENTE", 1, monto, registrado);
    }

    private static void ValidarQuincenaCaja(DateTime fecha, DateTime hoy)
    {
        if (fecha > hoy)
            throw new EscrituraChequeInvalidaException("No se pueden registrar documentos con fecha futura.");
        var mismoMes = fecha.Year == hoy.Year && fecha.Month == hoy.Month;
        var mesAnterior = hoy.AddMonths(-1);
        if ((mismoMes && (hoy.Day <= 15 ? fecha.Day <= 15 : fecha.Day >= 16 || hoy.Day == 16)) ||
            (hoy.Day == 1 && fecha.Year == mesAnterior.Year && fecha.Month == mesAnterior.Month && fecha.Day >= 16))
            return;
        throw new EscrituraChequeInvalidaException(
            "El documento no corresponde a la quincena habilitada. La primera quincena cierra el día 16 y la segunda quincena cierra el día 1 del mes siguiente.");
    }

    private static async Task<int> GuardarReciboCajaAsync(DbConnection conexion, DbTransaction tx, ReciboCapturaCaja recibo,
        int tipo, int usuario, string? nombre, DateTime ahora, CancellationToken ct)
    {
        var codigo = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT codigo FROM finanzas.TipoDocumentoNoFiscal WHERE idTipoDocumentoNoFiscal=@IdTipoDocumentoNoFiscal;
            """, new { recibo.IdTipoDocumentoNoFiscal }, tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("El tipo de documento no fiscal seleccionado no existe.");
        var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.DocumentoNoFiscal (idTipoDocumentoNoFiscal,numeroDocumento,fechaEmision,montoTotal,dpiProveedor,
                noDeposito,nombreLiquida,concepto,idTipoLiquidacion,estadoInterno,creadoPor,fechaCreado)
            OUTPUT INSERTED.idDocumentoNoFiscal
            VALUES (@IdTipoDocumentoNoFiscal,@Temporal,@Fecha,@MontoTotal,@Dpi,@Deposito,@Nombre,@Concepto,@Tipo,1,@Usuario,@Ahora);
            """, new { recibo.IdTipoDocumentoNoFiscal, Temporal = $"TMP-{Guid.NewGuid():N}", Fecha = recibo.FechaEmision.ToDateTime(TimeOnly.MinValue),
                recibo.MontoTotal, Dpi = Limitar(recibo.DpiProveedor?.Trim(), 13), Deposito = Limitar(recibo.NoDeposito?.Trim(), 10),
                Nombre = Limitar(nombre?.Trim(), 150), Concepto = Limitar(recibo.ConceptoDocumento?.Trim(), 255), Tipo = tipo, Usuario = usuario,
                Ahora = ahora }, tx, cancellationToken: ct));
        var numero = FormattableString.Invariant($"{codigo}-{ahora.Year}-{id:D5}");
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.DocumentoNoFiscal SET numeroDocumento=@Numero WHERE idDocumentoNoFiscal=@Id;
            """, new { Id = id, Numero = numero }, tx, cancellationToken: ct));
        return id;
    }

    private sealed record FondoCaja(int IdCheque, int IdUbicacion, string NumeroCheque, decimal MontoCheque, decimal SaldoActual,
        DateTime FechaAsignacion, DateTime? FechaVencimiento, int? IdBanco, int IdEstado);
}
