using System.Data;
using System.Data.Common;
using Dapper;
using Finanzas.Application.Common;
using Finanzas.Application.Liquidaciones;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    private const int EstadoChequeAnulado = 1205;

    public async Task<ChequeListado?> CrearAsync(EdicionCheque solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var tipo = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT codigo FROM finanzas.TipoLiquidacion WHERE idTipoLiquidacion = @IdTipoLiquidacion AND estado = 1;
            """, new { solicitud.IdTipoLiquidacion }, transaccion, cancellationToken: ct));
        var ubicacion = referencias.Ubicacion.FirstOrDefault(x => x.IdUbicacion == solicitud.IdUbicacion && x.Estado == 1);
        solicitud = NormalizarEdicion(solicitud, tipo, ubicacion);
        await ValidarDatosChequeAsync(conexion, transaccion, 0, solicitud, tipo, ubicacion, referencias, ct);

        var ahora = DateTime.UtcNow;
        var vencimiento = solicitud.FechaVencimiento?.Date;
        var plazo = tipo == "VIATICO_BODEGA" ? vencimiento?.AddDays(3) : vencimiento;
        int id;
        try
        {
            id = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT finanzas.Cheque (idTipoLiquidacion,idUsuarioAsignado,idBanco,idUbicacion,numeroCheque,
                    montoCheque,saldoActual,fechaAsignacion,fechaVencimiento,fechaLimiteRegistro,creadoPor,fechaCreado,idEstado,esReintegro)
                OUTPUT INSERTED.idCheque
                VALUES (@IdTipoLiquidacion,@IdUsuarioAsignado,@IdBanco,@IdUbicacion,@NumeroCheque,
                    @MontoCheque,@MontoCheque,@FechaAsignacion,@Vencimiento,@Plazo,@UsuarioId,@Ahora,@Estado,@EsReintegro);
                """, new { solicitud.IdTipoLiquidacion, solicitud.IdUsuarioAsignado, solicitud.IdBanco, solicitud.IdUbicacion,
                    solicitud.NumeroCheque, solicitud.MontoCheque, FechaAsignacion = solicitud.FechaAsignacion.Date, Vencimiento = vencimiento,
                    Plazo = plazo, contexto.UsuarioId, Ahora = ahora, Estado = EstadoChequeAsignado, EsReintegro = solicitud.EsReintegro ?? false },
                transaccion, cancellationToken: ct));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new EscrituraChequeInvalidaException("Ya existe un cheque registrado con ese número.");
        }
        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, id, ct)
            ?? throw new ExternalServiceUnavailableException("No fue posible recuperar el cheque creado.");
        var estado = new
        {
            cheque.IdCheque, cheque.IdTipoLiquidacion, cheque.IdUsuarioAsignado, cheque.IdBanco, cheque.IdUbicacion, cheque.NumeroCheque,
            cheque.EsReintegro, cheque.MontoCheque, cheque.SaldoActual, cheque.FechaAsignacion, cheque.FechaVencimiento, cheque.FechaLimiteRegistro,
            cheque.IdEstado, cheque.CreadoPor, cheque.FechaCreado, ModificadoPor = (int?)null, FechaModificado = (DateTime?)null, cheque.EstadoCheque
        };
        var parametros = ParametrosConAuditoria(cheque, contexto, ahora, "CREAR_CHEQUE",
            "Cheque creado desde administracion finanzas.", estado, solicitud);
        await GuardarCambioAsync(conexion, transaccion, "", parametros, ct);
        await transaccion.CommitAsync(ct);
        await PublicarChequeAsync(cheque, "CREADO");
        return MapearCheque(cheque, referencias);
    }

    public async Task<ChequeListado?> EditarAsync(int idCheque, EdicionCheque solicitud, ContextoOperacion contexto, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var transaccion = await conexion.BeginTransactionAsync(ct);
        var cheque = await LeerChequeParaEscrituraAsync(conexion, transaccion, idCheque, ct);
        if (cheque is null)
            return null;

        var tipo = await conexion.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT codigo FROM finanzas.TipoLiquidacion WHERE idTipoLiquidacion = @IdTipoLiquidacion AND estado = 1;
            """, new { solicitud.IdTipoLiquidacion }, transaccion, cancellationToken: ct));
        var ubicacion = referencias.Ubicacion.FirstOrDefault(x => x.IdUbicacion == solicitud.IdUbicacion && x.Estado == 1);
        solicitud = NormalizarEdicion(solicitud, tipo, ubicacion);
        await ValidarDatosChequeAsync(conexion, transaccion, idCheque, solicitud, tipo, ubicacion, referencias, ct);

        if (solicitud.MontoCheque != cheque.MontoCheque)
            throw new EscrituraChequeInvalidaException("El monto del cheque no puede modificarse una vez creado.");
        if (solicitud.IdTipoLiquidacion != cheque.IdTipoLiquidacion)
            throw new EscrituraChequeInvalidaException("El tipo de liquidación no puede modificarse una vez creado el cheque.");
        if (solicitud.FechaAsignacion.Date != cheque.FechaAsignacion.Date)
            throw new EscrituraChequeInvalidaException("La fecha de asignación no puede modificarse una vez creado el cheque.");
        if (solicitud.FechaVencimiento?.Date != cheque.FechaVencimiento?.Date)
            throw new EscrituraChequeInvalidaException("La fecha final del periodo no puede modificarse. Si el cheque necesita más tiempo, usa \"Extender plazo\".");
        if (solicitud.IdUsuarioAsignado != cheque.IdUsuarioAsignado && (cheque.IdEstado != EstadoChequeAsignado || cheque.SaldoActual != cheque.MontoCheque))
            throw new EscrituraChequeInvalidaException("El usuario asignado solo puede cambiarse mientras el cheque está asignado y sin uso.");

        var estadoAnterior = new
        {
            cheque.IdUsuarioAsignado, cheque.IdBanco, cheque.IdUbicacion, cheque.NumeroCheque,
            cheque.EstadoCheque, cheque.EsReintegro, cheque.FechaVencimiento, cheque.FechaLimiteRegistro
        };
        var estadoSolicitado = solicitud.EstadoCheque.Trim().ToUpperInvariant();
        var (idEstado, estadoCheque) = estadoSolicitado switch
        {
            "ANULADO" => (EstadoChequeAnulado, "ANULADO"),
            "ASIGNADO" when cheque.IdEstado == EstadoChequeAnulado => (EstadoChequeAsignado, "ASIGNADO"),
            _ => (cheque.IdEstado, cheque.EstadoCheque)
        };
        cheque = cheque with
        {
            IdUsuarioAsignado = solicitud.IdUsuarioAsignado, IdBanco = solicitud.IdBanco, IdUbicacion = solicitud.IdUbicacion,
            NumeroCheque = solicitud.NumeroCheque, EsReintegro = solicitud.EsReintegro ?? cheque.EsReintegro,
            IdEstado = idEstado, EstadoCheque = estadoCheque, SaldoActual = Math.Min(cheque.SaldoActual, cheque.MontoCheque)
        };

        var ahora = DateTime.UtcNow;
        var estadoNuevo = new
        {
            cheque.IdCheque, cheque.IdTipoLiquidacion, cheque.IdUsuarioAsignado, cheque.IdBanco, cheque.IdUbicacion, cheque.NumeroCheque,
            cheque.EsReintegro, cheque.MontoCheque, cheque.SaldoActual, cheque.FechaAsignacion, cheque.FechaVencimiento, cheque.FechaLimiteRegistro,
            cheque.IdEstado, cheque.CreadoPor, cheque.FechaCreado, ModificadoPor = contexto.UsuarioId, FechaModificado = ahora, cheque.EstadoCheque
        };
        var parametros = ParametrosConAuditoria(cheque, contexto, ahora, "ACTUALIZAR_CHEQUE",
            "Cheque actualizado desde administracion finanzas.", estadoNuevo, new { EstadoAnterior = estadoAnterior, Solicitud = solicitud });
        parametros.AddDynamicParams(new
        {
            cheque.IdUsuarioAsignado, cheque.IdBanco, cheque.IdUbicacion, cheque.EsReintegro, cheque.IdEstado, cheque.SaldoActual
        });
        parametros.Add("NumeroCheque", cheque.NumeroCheque, DbType.AnsiString, size: 255);
        try
        {
            await GuardarCambioAsync(conexion, transaccion, """
                UPDATE finanzas.Cheque
                SET idUsuarioAsignado = @IdUsuarioAsignado, idBanco = @IdBanco, idUbicacion = @IdUbicacion,
                    numeroCheque = @NumeroCheque, esReintegro = @EsReintegro, idEstado = @IdEstado,
                    saldoActual = @SaldoActual, modificadoPor = @UsuarioId, fechaModificado = @FechaActual
                WHERE idCheque = @IdCheque;
                """, parametros, ct);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new EscrituraChequeInvalidaException("Ya existe un cheque registrado con ese número.");
        }

        await transaccion.CommitAsync(ct);
        await PublicarChequeAsync(cheque, "ACTUALIZADO");
        return MapearCheque(cheque, referencias);
    }

    private static async Task ValidarDatosChequeAsync(DbConnection conexion, DbTransaction transaccion, int idCheque,
        EdicionCheque solicitud, string? tipo, UbicacionReferencia? ubicacion, Referencias referencias, CancellationToken ct)
    {
        if (solicitud.NumeroCheque.Length == 0)
            throw new EscrituraChequeInvalidaException("El número de cheque es obligatorio.");
        if (solicitud.NumeroCheque.Length > 255)
            throw new EscrituraChequeInvalidaException("El número de cheque no puede tener más de 255 caracteres.");
        var numero = new DbString { Value = solicitud.NumeroCheque, IsAnsi = true, Length = 255 };
        if (solicitud.NumeroCheque.Contains("reintegro", StringComparison.OrdinalIgnoreCase) && !await conexion.ExecuteScalarAsync<bool>(
            new CommandDefinition("""
                SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM finanzas.Cheque WHERE idCheque = @Id AND numeroCheque = @Numero
                ) THEN 1 ELSE 0 END AS bit);
                """, new { Id = idCheque, Numero = numero }, transaccion, cancellationToken: ct)))
            throw new EscrituraChequeInvalidaException("El número de cheque no debe incluir 'Reintegro'. Ingresa únicamente el número o correlativo.");
        if (solicitud.MontoCheque <= 0)
            throw new EscrituraChequeInvalidaException("El monto del cheque debe ser mayor que cero.");

        var banco = referencias.Banco.FirstOrDefault(x => x.IdBanco == solicitud.IdBanco && x.Estado == 1);
        if (solicitud.IdBanco.HasValue && banco is null)
            throw new EscrituraChequeInvalidaException("El banco seleccionado no existe o no está activo.");
        if (tipo is null)
            throw new EscrituraChequeInvalidaException("El tipo de liquidación seleccionado no existe o no está activo.");
        if (tipo == "VIATICO_BODEGA" && !solicitud.FechaVencimiento.HasValue)
            throw new EscrituraChequeInvalidaException("La fecha final del periodo es obligatoria para Viáticos Bodega.");
        if (solicitud.FechaVencimiento?.Date < solicitud.FechaAsignacion.Date)
            throw new EscrituraChequeInvalidaException("La fecha final del periodo no puede ser anterior a la fecha de asignación.");
        if (!solicitud.IdUbicacion.HasValue)
            throw new EscrituraChequeInvalidaException("La ubicación es obligatoria para asignar el cheque.");
        if (ubicacion is null)
            throw new EscrituraChequeInvalidaException("La ubicación seleccionada no existe o no está activa.");
        if ((tipo == "VIATICO_BODEGA" && ubicacion.IdTipoUbicacion != 2) ||
            (tipo == "CAJA_CHICA_RESTAURANTE" && ubicacion.IdTipoUbicacion != 1))
            throw new EscrituraChequeInvalidaException("La ubicación seleccionada no corresponde al flujo de liquidación indicado.");

        var idDepartamento = referencias.Municipio.FirstOrDefault(x => x.IdMunicipio == ubicacion.IdMunicipio)?.IdDepartamento;
        var paisUbicacion = referencias.Departamento.FirstOrDefault(x => x.IdDepartamento == idDepartamento)?.IdPais ?? 0;
        if (paisUbicacion == 0)
            throw new EscrituraChequeInvalidaException("No se pudo determinar el país de la ubicación seleccionada.");
        if (solicitud.IdPais.HasValue && solicitud.IdPais != paisUbicacion)
            throw new EscrituraChequeInvalidaException("La ubicación seleccionada no pertenece al país operativo.");
        if (banco is not null)
        {
            if (banco.IdPais == 0)
                throw new EscrituraChequeInvalidaException("No se pudo determinar el país del banco seleccionado.");
            if (solicitud.IdPais.HasValue && solicitud.IdPais != banco.IdPais)
                throw new EscrituraChequeInvalidaException("El banco seleccionado no pertenece al país operativo.");
            if (banco.IdPais != paisUbicacion)
                throw new EscrituraChequeInvalidaException("El banco y la ubicación seleccionados pertenecen a países distintos.");
        }

        if (tipo == "CAJA_CHICA_RESTAURANTE" && await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.Cheque WITH (UPDLOCK, HOLDLOCK)
                WHERE idTipoLiquidacion = @IdTipoLiquidacion AND idUbicacion = @IdUbicacion AND idCheque <> @Id
            ) THEN 1 ELSE 0 END AS bit);
            """, new { solicitud.IdTipoLiquidacion, solicitud.IdUbicacion, Id = idCheque }, transaccion, cancellationToken: ct)))
            throw new EscrituraChequeInvalidaException("Ya existe un cheque de caja chica restaurante asignado para esa tienda.");

        if (!referencias.Usuario.Any(x => x.IdUsuario == solicitud.IdUsuarioAsignado && x.Estado == 1))
            throw new EscrituraChequeInvalidaException("El usuario asignado no existe o no está activo.");
        if (await conexion.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN EXISTS (
                SELECT 1 FROM finanzas.Cheque WITH (UPDLOCK, HOLDLOCK)
                WHERE numeroCheque = @Numero AND idCheque <> @Id
            ) THEN 1 ELSE 0 END AS bit);
            """, new { Id = idCheque, Numero = numero }, transaccion, cancellationToken: ct)))
            throw new EscrituraChequeInvalidaException("Ya existe un cheque registrado con ese número.");
    }

    private static EdicionCheque NormalizarEdicion(EdicionCheque solicitud, string? tipo, UbicacionReferencia? ubicacion)
    {
        if (!string.Equals(tipo, "CAJA_CHICA_RESTAURANTE", StringComparison.OrdinalIgnoreCase))
            return solicitud with { NumeroCheque = solicitud.NumeroCheque?.Trim() ?? string.Empty };
        var numero = solicitud.IdUbicacion.HasValue
            ? NumeroCajaChica(ubicacion?.CodigoUbicacion) : solicitud.NumeroCheque?.Trim() ?? string.Empty;
        return solicitud with { NumeroCheque = numero, FechaVencimiento = null };
    }

    private static string NumeroCajaChica(string? codigo)
    {
        var normalizado = codigo?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalizado))
            return "CCHTB00-0001";
        if (int.TryParse(normalizado, out var numero))
            return $"CCHTB{numero:00}-0001";
        if (normalizado.StartsWith("TB", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(new string(normalizado.Skip(2).Where(char.IsDigit).ToArray()), out numero))
            return $"CCHTB{numero:00}-0001";
        return $"CCH{new string(normalizado.Where(char.IsLetterOrDigit).ToArray())}-0001";
    }
}
