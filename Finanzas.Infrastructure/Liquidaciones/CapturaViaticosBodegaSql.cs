using System.Data;
using System.Data.Common;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<IReadOnlyList<ChequeListadoBodega>> ChequesConViaticosAsync(CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var cheques = (await conexion.QueryAsync<ChequeConViaticos>(new CommandDefinition("""
            SELECT c.idCheque,c.numeroCheque,c.idBanco,e.codigo AS estadoCheque FROM finanzas.Cheque c
            JOIN finanzas.CatalogoEstado e ON e.idCatalogoEstado=c.idEstado
            WHERE EXISTS (
                SELECT 1 FROM finanzas.Liquidacion l JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion=l.idTipoLiquidacion
                WHERE l.idCheque=c.idCheque AND t.codigo='VIATICO_BODEGA'
            )
            ORDER BY c.numeroCheque;
            """, cancellationToken: ct))).AsList();
        if (cheques.Count == 0)
            return [];
        var bancos = (await ReferenciasAsync(ct)).Banco.ToDictionary(x => x.IdBanco, x => x.Nombre);
        return cheques.Select(x => new ChequeListadoBodega(x.IdCheque, x.NumeroCheque,
            x.IdBanco is int banco ? bancos.GetValueOrDefault(banco) : null, x.EstadoCheque)).ToArray();
    }

    public async Task<ContextoCapturaBodega> ContextoCapturaBodegaAsync(int usuario, int? pais, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition("""
            DECLARE @Tipo int = (SELECT TOP (1) idTipoLiquidacion FROM finanzas.TipoLiquidacion WHERE codigo='VIATICO_BODEGA' AND estado=1);
            SELECT idTipoLiquidacion,nombre,codigo FROM finanzas.TipoLiquidacion WHERE idTipoLiquidacion=@Tipo;
            SELECT idTipoDocumentoNoFiscal AS value,nombre AS label FROM finanzas.TipoDocumentoNoFiscal WHERE estado=1 ORDER BY nombre;
            SELECT idDescripcionLiquidacion,idTipoLiquidacion,nombre FROM finanzas.DescripcionLiquidacion
            WHERE idTipoLiquidacion=@Tipo AND estado=1 ORDER BY nombre;
            SELECT idCheque,idUsuarioAsignado,idBanco,idUbicacion,numeroCheque,montoCheque,saldoActual,fechaAsignacion,
                fechaVencimiento,fechaLimiteRegistro,idEstado
            FROM finanzas.Cheque WHERE idUsuarioAsignado=@Usuario AND idTipoLiquidacion=@Tipo AND idEstado IN (1200,1201,1202,1203)
            ORDER BY fechaAsignacion DESC,idCheque DESC;
            """, new { Usuario = usuario }, cancellationToken: ct));
        var tipo = await resultados.ReadSingleOrDefaultAsync<TipoLiquidacion>()
            ?? throw new EscrituraChequeInvalidaException("No existe un tipo de liquidación activo para Viáticos Bodega.");
        var documentos = (await resultados.ReadAsync<OpcionCheque<int>>()).AsList();
        var descripciones = (await resultados.ReadAsync<DescripcionLiquidacionOptionResponse>()).AsList();
        var cheques = await resultados.ReadAsync<ChequeDisponibleBodega>();
        var departamentos = referencias.Departamento.Where(x => x.Estado == 1 && (pais is null || x.IdPais == pais))
            .Select(x => new DepartamentoCapturaBodega(x.IdDepartamento, x.IdRegion, x.Nombre)).ToArray();
        var regionesActivas = departamentos.Select(x => x.IdRegion).OfType<int>().ToHashSet();
        var regiones = (referencias.Region ?? []).Where(x => pais is null || regionesActivas.Contains(x.IdRegion)).ToArray();
        var usuarios = referencias.Usuario.Where(x => x.Estado == 1).Select(x => new OpcionCheque<int>(x.IdUsuario, x.Nombre)).ToArray();
        var bancos = referencias.Banco.ToDictionary(x => x.IdBanco, x => x.Nombre);
        var departamentoPais = referencias.Departamento.ToDictionary(x => x.IdDepartamento, x => x.IdPais);
        var municipios = referencias.Municipio.ToDictionary(x => x.IdMunicipio, x => x.IdDepartamento);
        var bodegas = referencias.Ubicacion.Where(x => x.IdTipoUbicacion == 2 && (pais is null ||
            (municipios.TryGetValue(x.IdMunicipio, out var dpto) && departamentoPais.TryGetValue(dpto, out var idPais) && idPais == pais)))
            .ToDictionary(x => x.IdUbicacion, x => x.Nombre);
        var activos = cheques.Where(x => x.IdUbicacion is int ubicacion && bodegas.ContainsKey(ubicacion))
            .Select(x => new ChequeCapturaBodega(x.IdCheque, x.IdUsuarioAsignado, x.IdBanco, x.IdUbicacion, x.NumeroCheque,
                x.MontoCheque, x.SaldoActual, x.FechaAsignacion, x.FechaVencimiento, x.FechaLimiteRegistro,
                x.IdBanco is int banco ? bancos.GetValueOrDefault(banco) : null, bodegas[x.IdUbicacion!.Value], x.IdEstado switch
                {
                    1200 => "ASIGNADO",
                    1201 => "EN_USO",
                    1202 => "PENDIENTE_VALIDACION",
                    _ => "CIERRE_RECHAZADO"
                })).ToArray();
        var activo = activos.FirstOrDefault(x => x.EstadoCheque == "EN_USO") ?? activos.FirstOrDefault(x => x.EstadoCheque == "ASIGNADO");
        var fechaLimite = (activo?.FechaLimiteRegistro ?? activo?.FechaVencimiento)?.Date;
        var hoy = DateTime.UtcNow.AddHours(-6).Date;
        var enviado = activos.Any(x => x.EstadoCheque == "PENDIENTE_VALIDACION");
        var rechazado = activos.Any(x => x.EstadoCheque == "CIERRE_RECHAZADO");
        var pendiente = enviado || rechazado || fechaLimite < hoy;
        var mensaje = (enviado, rechazado, fechaLimite) switch
        {
            (true, _, _) => "Tu cheque ya fue enviado a validacion. Debes esperar aprobacion de Finanzas.",
            (_, true, _) => "Tu cierre de cheque fue rechazado. Debes corregirlo y reenviarlo antes de registrar nuevos viaticos.",
            (_, _, DateTime limite) when limite < hoy => "El plazo para registrar documentos en tu cheque ya finalizo. Debes enviarlo a cierre antes de registrar nuevos viaticos.",
            (_, _, DateTime limite) when limite == hoy => "El plazo de registro de tu cheque finaliza hoy. Aun puedes ingresar documentos del periodo vigente durante este dia.",
            (_, _, DateTime limite) when limite <= hoy.AddDays(3) => "El plazo para registrar documentos en tu cheque esta proximo a finalizar. Verifica que todas tus facturas hayan completado el proceso de revision.",
            _ => null
        };
        return new(tipo.IdTipoLiquidacion, tipo.Codigo, tipo.Nombre, documentos, descripciones, usuarios, regiones, departamentos,
            activos, activo, pendiente, mensaje);
    }

    public Task<ViaticoBodegaRegistrado> RegistrarFacturaAsync(CapturaFacturaBodega solicitud, ContextoOperacion contexto, CancellationToken ct) =>
        RegistrarViaticoAsync(new(solicitud.IdDescripcionLiquidacion, solicitud.NombreQuienLiquida, solicitud.IdDepartamento,
            solicitud.Observaciones, solicitud.NumeroPlaca, solicitud.Kilometraje, solicitud.NumeroParcial),
            solicitud.IdFacturaSat, null, solicitud, contexto, ct);

    public Task<ViaticoBodegaRegistrado> RegistrarReciboAsync(CapturaReciboBodega solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        if (solicitud.MontoTotal is <= 0 or >= 150)
            throw new EscrituraChequeInvalidaException("El monto del documento no fiscal debe ser mayor a Q0.00 y menor a Q150.00.");
        return RegistrarViaticoAsync(new(solicitud.IdDescripcionLiquidacion, solicitud.NombreQuienLiquida, solicitud.IdDepartamento,
            solicitud.Observaciones, solicitud.NumeroPlaca, solicitud.Kilometraje, solicitud.NumeroParcial),
            null, solicitud, solicitud, contexto, ct);
    }

    private async Task<ViaticoBodegaRegistrado> RegistrarViaticoAsync(DatosViaticoBodega captura, int? idFactura,
        CapturaReciboBodega? recibo, object solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        var usuario = contexto.UsuarioId ?? throw new UnauthorizedAccessException("La sesión no identifica al usuario.");
        if (string.IsNullOrWhiteSpace(captura.Nombre))
            throw new EscrituraChequeInvalidaException("El nombre de quien liquida es obligatorio.");
        var referencias = await ReferenciasAsync(ct);
        var departamento = referencias.Departamento.SingleOrDefault(x => x.IdDepartamento == captura.Departamento && x.Estado == 1)
            ?? throw new EscrituraChequeInvalidaException("El departamento seleccionado no existe o no está activo.");
        var region = departamento.IdRegion
            ?? throw new EscrituraChequeInvalidaException("El departamento seleccionado no tiene una región asignada.");

        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var ahora = DateTime.UtcNow;
        var hoy = ahora.AddHours(-6).Date;
        using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.Cheque WITH (UPDLOCK,HOLDLOCK) WHERE idUsuarioAsignado=@Usuario
                AND (idEstado IN (1202,1203) OR (idEstado IN (1200,1201) AND CONVERT(date,COALESCE(fechaLimiteRegistro,fechaVencimiento))<@Hoy))
            ) THEN 1 ELSE 0 END AS bit);

            SELECT TOP(1) idTipoLiquidacion FROM finanzas.TipoLiquidacion WHERE codigo='VIATICO_BODEGA' AND estado=1;
            """, new { Usuario = usuario, Hoy = hoy }, tx, cancellationToken: ct));
        if (await resultados.ReadSingleAsync<bool>())
            throw new EscrituraChequeInvalidaException("Debes cerrar o reenviar tu cheque pendiente antes de registrar nuevos viáticos.");
        var tipo = await resultados.ReadSingleOrDefaultAsync<int?>()
            ?? throw new EscrituraChequeInvalidaException("No existe un tipo de liquidación activo para Viáticos Bodega.");
        var idCheque = await conexion.ExecuteScalarAsync<int?>(new CommandDefinition("""
            SELECT TOP(1) idCheque FROM finanzas.Cheque WITH (UPDLOCK,HOLDLOCK)
            WHERE idUsuarioAsignado=@Usuario AND idTipoLiquidacion=@Tipo AND idEstado IN (1200,1201)
            ORDER BY idEstado DESC,fechaAsignacion DESC,idCheque DESC;
            """, new { Usuario = usuario, Tipo = tipo }, tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("No tienes un cheque activo asignado para registrar viáticos.");
        var cheque = await LeerChequeParaEscrituraAsync(conexion, tx, idCheque, ct)
            ?? throw new EscrituraChequeInvalidaException("No se encontró el cheque activo asignado.");
        var parcial = ParcialActual(await CargarCortesAsync(conexion, idCheque, tx, ct));
        if (captura.Parcial is { } esperado && esperado != parcial)
            throw new EscrituraChequeInvalidaException($"La captura del parcial cambió. Ahora está abierto el Parcial {parcial}. Actualiza y revisa antes de guardar.");

        var concepto = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT nombre FROM finanzas.DescripcionLiquidacion
            WHERE idDescripcionLiquidacion=@Descripcion AND idTipoLiquidacion=@Tipo AND estado=1;
            """, new { captura.Descripcion, Tipo = tipo }, tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("La descripción de liquidación no corresponde a Viáticos Bodega.");
        if (cheque.IdUbicacion is not > 0)
            throw new EscrituraChequeInvalidaException("El cheque activo no tiene una ubicación de Bodega configurada.");
        var cuenta = await ResolverCuentaBodegaAsync(conexion, tx, referencias, cheque.IdUbicacion.Value, captura.Descripcion, concepto, ct);
        DateTime fechaGasto;
        decimal monto;
        if (idFactura is int factura)
        {
            var documento = (await RegistroExpedienteSql.LeerFacturasAsync(conexion, tx, [factura], ct))[factura];
            fechaGasto = documento.FechaEmision.Date;
            monto = documento.MontoTotal;
        }
        else
        {
            fechaGasto = recibo!.FechaEmision.ToDateTime(TimeOnly.MinValue);
            monto = recibo.MontoTotal;
        }

        if (fechaGasto < cheque.FechaAsignacion.Date || fechaGasto > cheque.FechaVencimiento?.Date)
            throw new EscrituraChequeInvalidaException(recibo is null ? "La factura SAT no pertenece al rango vigente del cheque activo."
                : "El documento no fiscal no pertenece al periodo vigente del cheque activo.");
        if (cheque.SaldoActual < monto)
            throw new EscrituraChequeInvalidaException(recibo is null ? "El saldo actual del cheque no cubre el monto total de la factura."
                : "El saldo actual del cheque no cubre el monto del documento no fiscal.");

        var requiereVehiculo = concepto.Contains("COMBUST", StringComparison.OrdinalIgnoreCase)
            || concepto.Contains("GASOL", StringComparison.OrdinalIgnoreCase);
        var placa = requiereVehiculo ? Limitar(captura.Placa?.Trim(), 10) : null;
        var kilometraje = requiereVehiculo ? captura.Kilometraje : null;
        var observaciones = string.IsNullOrWhiteSpace(captura.Observaciones) ? null : Limitar(captura.Observaciones.Trim(), 500);
        var datos = new DatosGastoBodega(tipo, captura.Departamento, region, captura.Descripcion, usuario, ahora, fechaGasto, monto,
            Limitar(captura.Nombre.Trim(), 255)!, observaciones, placa, kilometraje);
        int? idRecibo = recibo is null ? null : await GuardarReciboBodegaAsync(conexion, tx, datos, recibo, ct);
        var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.Liquidacion (idTipoLiquidacion,idCheque,numeroParcial,idUbicacion,idUsuarioSolicitante,numeroLiquidacion,
                fechaLiquidacion,montoTotal,idEstadoActual,observaciones,creadoPor,fechaCreado)
            VALUES (@Tipo,@IdCheque,@Parcial,@Ubicacion,@Usuario,@Temporal,CONVERT(date,@Ahora),@Monto,1000,@Observaciones,@Usuario,@Ahora);
            SELECT CONVERT(int,SCOPE_IDENTITY());
            """, new { datos.Tipo, IdCheque = idCheque, Parcial = parcial, Ubicacion = cheque.IdUbicacion, datos.Usuario,
                Temporal = $"TMP-VB-{Guid.NewGuid():N}", datos.Ahora, datos.Monto, datos.Observaciones }, tx, cancellationToken: ct));
        var numero = FormattableString.Invariant($"VB-{ahora.Year}-{id:D6}");
        var saldo = cheque.SaldoActual - monto;
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.Liquidacion SET numeroLiquidacion=@Numero WHERE idLiquidacion=@Id;

            INSERT finanzas.LiquidacionDetalle (idLiquidacion,idDescripcionLiquidacion,idCuentaContable,idFacturaSat,idDocumentoNoFiscal,
                idDepartamento,fechaGasto,concepto,descripcion,nombreLiquidador,monto,idEstadoDetalle,numeroPlaca,kilometraje,creadoPor,fechaCreado)
            VALUES (@Id,@Descripcion,@Cuenta,@IdFactura,@IdRecibo,@Departamento,@FechaGasto,@Concepto,@Observaciones,
                @Nombre,@Monto,1100,@Placa,@Kilometraje,@Usuario,@Ahora);

            UPDATE finanzas.Cheque SET saldoActual=@Saldo,idEstado=1201,modificadoPor=@Usuario,fechaModificado=@Ahora WHERE idCheque=@IdCheque;

            INSERT finanzas.LiquidacionHistorialEstado (idLiquidacion,idEstado,comentario,usuarioAccion,fechaAccion)
            VALUES (@Id,1000,CASE WHEN @IdRecibo IS NULL THEN 'Viatico de bodega registrado. Pendiente de revision por gerente de logistica.'
                ELSE 'Documento no fiscal de viatico bodega registrado. Pendiente de revision por gerente de logistica.' END,@Usuario,@Ahora);
            """, new { Id = id, Numero = numero, datos.Descripcion, Cuenta = cuenta, IdFactura = idFactura, IdRecibo = idRecibo,
                datos.Departamento, datos.FechaGasto, Concepto = concepto, datos.Observaciones, datos.Nombre, datos.Monto, datos.Placa,
                datos.Kilometraje, datos.Usuario, datos.Ahora, Saldo = saldo, IdCheque = idCheque }, tx, cancellationToken: ct));
        await RegistroExpedienteSql.AuditarExpedienteAsync(conexion, tx, new(id, usuario, ahora, Limitar(contexto.IpOrigen, 50)),
            recibo is null ? "CREAR_VIATICO_BODEGA" : "CREAR_VIATICO_BODEGA_RECIBO", "REVISION_GERENTE",
            recibo is null ? "Liquidacion de viaticos bodega creada." : "Liquidacion de viaticos bodega con documento no fiscal creada.",
            solicitud, ct);
        await tx.CommitAsync(ct);
        return new(id, numero, idCheque, saldo, "REVISION_GERENTE", ahora, parcial);
    }

    private static async Task<int> ResolverCuentaBodegaAsync(DbConnection conexion, DbTransaction tx, Referencias referencias,
        int ubicacion, int descripcion, string concepto, CancellationToken ct)
    {
        var sinCuenta = $"No existe una cuenta contable activa en la Bodega del cheque para el tipo de gasto '{concepto}'.";
        if (!referencias.Ubicacion.Any(x => x.IdUbicacion == ubicacion && x.IdTipoUbicacion == 2))
            throw new EscrituraChequeInvalidaException(sinCuenta);
        var cuentas = (await conexion.QueryAsync<int>(new CommandDefinition("""
            SELECT DISTINCT TOP(2) c.idCuentaContable FROM finanzas.TipoGastoCuentaContable t
            INNER JOIN finanzas.CuentaContable c ON c.idCuentaContable=t.idCuentaContable
            WHERE t.idDescripcionLiquidacion=@Descripcion AND c.idUbicacion=@Ubicacion AND c.estado=1;
            """, new { Descripcion = descripcion, Ubicacion = ubicacion }, tx, cancellationToken: ct))).AsList();
        return cuentas.Count switch
        {
            1 => cuentas[0],
            0 => throw new EscrituraChequeInvalidaException(sinCuenta),
            _ => throw new EscrituraChequeInvalidaException(
                $"Existe más de una cuenta activa en la Bodega del cheque para el tipo de gasto '{concepto}'. Corrige la configuración contable antes de continuar.")
        };
    }

    private static async Task<int> GuardarReciboBodegaAsync(DbConnection conexion, DbTransaction tx, DatosGastoBodega gasto,
        CapturaReciboBodega recibo, CancellationToken ct)
    {
        var codigo = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT codigo FROM finanzas.TipoDocumentoNoFiscal WHERE idTipoDocumentoNoFiscal=@IdTipoDocumentoNoFiscal;
            """, new { recibo.IdTipoDocumentoNoFiscal }, tx, cancellationToken: ct))
            ?? throw new EscrituraChequeInvalidaException("El tipo de documento no fiscal seleccionado no existe.");
        var id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            INSERT finanzas.DocumentoNoFiscal (idTipoDocumentoNoFiscal,numeroDocumento,fechaEmision,montoTotal,dpiProveedor,noDeposito,
                nombreLiquida,concepto,idDescripcionLiquidacion,idDepartamento,idRegion,numeroPlaca,kilometraje,idTipoLiquidacion,
                estadoInterno,creadoPor,fechaCreado)
            OUTPUT INSERTED.idDocumentoNoFiscal
            VALUES (@IdTipoDocumentoNoFiscal,@Temporal,@FechaGasto,@Monto,@Dpi,@Deposito,@Nombre,@Concepto,@Descripcion,
                @Departamento,@Region,@Placa,@Kilometraje,@Tipo,1,@Usuario,@Ahora);
            """, new { recibo.IdTipoDocumentoNoFiscal, Temporal = $"TMP-{Guid.NewGuid():N}", gasto.FechaGasto, gasto.Monto,
                Dpi = Limitar(recibo.DpiProveedor?.Trim(), 13), Deposito = Limitar(recibo.NoDeposito?.Trim(), 10),
                Nombre = Limitar(gasto.Nombre, 150), Concepto = Limitar(gasto.Observaciones, 255), gasto.Descripcion,
                gasto.Departamento, gasto.Region, gasto.Placa, gasto.Kilometraje, gasto.Tipo, gasto.Usuario, gasto.Ahora },
            tx, cancellationToken: ct));
        var numero = FormattableString.Invariant($"{codigo}-{gasto.Ahora.Year}-{id:D5}");
        await conexion.ExecuteAsync(new CommandDefinition("""
            UPDATE finanzas.DocumentoNoFiscal SET numeroDocumento=@Numero WHERE idDocumentoNoFiscal=@Id;
            """, new { Id = id, Numero = numero }, tx, cancellationToken: ct));
        return id;
    }

    private sealed record DatosViaticoBodega(int Descripcion, string Nombre, int Departamento, string? Observaciones,
        string? Placa, decimal? Kilometraje, int? Parcial);
    private sealed record DatosGastoBodega(int Tipo, int Departamento, int Region, int Descripcion, int Usuario,
        DateTime Ahora, DateTime FechaGasto, decimal Monto, string Nombre, string? Observaciones, string? Placa, decimal? Kilometraje);
    private sealed record ChequeDisponibleBodega(int IdCheque, int IdUsuarioAsignado, int? IdBanco, int? IdUbicacion,
        string NumeroCheque, decimal MontoCheque, decimal SaldoActual, DateTime FechaAsignacion, DateTime? FechaVencimiento,
        DateTime? FechaLimiteRegistro, int IdEstado);
    private sealed record ChequeConViaticos(int IdCheque, string NumeroCheque, int? IdBanco, string EstadoCheque);
}
