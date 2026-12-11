using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Auditoria;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed class NotasCreditoSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion) : INotasCredito
{
    private sealed record Restaurante(int IdRestaurante, int CodigoRestaurante, string Nombre, string? NombreGenerado, int IdMunicipio);
    private sealed record Municipio(int IdMunicipio, int IdDepartamento);
    private sealed record Departamento(int IdDepartamento, int IdPais);
    private sealed record Directorio(Restaurante[] Restaurantes, Municipio[] Municipios, Departamento[] Departamentos);
    private sealed record Registro(long IdNotaCreditoLibroVenta, int IdRestaurante, DateTime FechaOperacion, string SerieDocumento,
        long DocumentoReferencia, int CorrelativoDesde, int CorrelativoHasta, int TotalDocumentos, decimal MontoTotal, int Estado);

    private const string Tabla = "finanzas.NotaCreditoLibroVenta";
    private const string Columnas = """
        n.idNotaCreditoLibroVenta,n.idRestaurante,n.fechaOperacion,n.serieDocumento,n.documentoReferencia,
        n.correlativoDesde,n.correlativoHasta,n.totalDocumentos,n.montoTotal,n.estado
        """;
    private const string Filtros = """
        FROM finanzas.NotaCreditoLibroVenta n
        JOIN OPENJSON(@Tiendas) WITH (IdRestaurante int, Nombre nvarchar(250), NombreGenerado nvarchar(250)) t
            ON t.IdRestaurante=n.idRestaurante
        WHERE (@Inicio IS NULL OR n.fechaOperacion>=@Inicio) AND (@Fin IS NULL OR n.fechaOperacion<=@Fin)
            AND (@Buscar IS NULL OR n.serieDocumento LIKE @Buscar OR t.Nombre LIKE @Buscar OR t.NombreGenerado LIKE @Buscar
                OR n.documentoReferencia=@Documento OR n.montoTotal IN (@Monto,-@Monto))
        """;

    public async Task<CatalogoPagina<NotaCredito>> ListarAsync(NotaCreditoConsulta consulta, CancellationToken ct)
    {
        var directorio = await DirectorioAsync(ct);
        var tiendas = (from tienda in directorio.Restaurantes
            join municipio in directorio.Municipios on tienda.IdMunicipio equals municipio.IdMunicipio
            join departamento in directorio.Departamentos on municipio.IdDepartamento equals departamento.IdDepartamento
            where (consulta.IdPais is null || departamento.IdPais == consulta.IdPais)
                && (consulta.IdsRestaurante.Length == 0 || consulta.IdsRestaurante.Contains(tienda.IdRestaurante))
            select tienda).ToDictionary(tienda => tienda.IdRestaurante);
        if (tiendas.Count == 0) return new([], consulta.Page, consulta.PageSize, 0, 1);

        var entrada = new DynamicParameters();
        entrada.Add("Tiendas", JsonSerializer.Serialize(tiendas.Values));
        entrada.Add("Inicio", consulta.FechaInicio?.Date, DbType.Date);
        entrada.Add("Fin", consulta.FechaFin?.Date, DbType.Date);
        entrada.Add("Buscar", consulta.SearchTerm is null ? null : $"%{consulta.SearchTerm}%");
        entrada.Add("Documento", long.TryParse(consulta.SearchTerm, out var documento) ? documento : (long?)null, DbType.Int64);
        entrada.Add("Monto", LeerMonto(consulta.SearchTerm), DbType.Decimal);
        entrada.Add("Offset", (long)(consulta.Page - 1) * consulta.PageSize);
        entrada.Add("Tamano", consulta.PageSize);
        await using var conexion = conexiones.CreateConnection();
        await using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition($"""
            SELECT COUNT(*) {Filtros};
            SELECT {Columnas} {Filtros}
            ORDER BY n.fechaOperacion DESC,n.idNotaCreditoLibroVenta DESC OFFSET @Offset ROWS FETCH NEXT @Tamano ROWS ONLY;
            """, entrada, cancellationToken: ct));
        var total = await resultados.ReadSingleAsync<int>();
        var filas = await resultados.ReadAsync<Registro>();
        return new(filas.Select(fila => Mapear(fila, tiendas[fila.IdRestaurante])).ToArray(),
            consulta.Page, consulta.PageSize, total, Math.Max(1, (int)Math.Ceiling((double)total / consulta.PageSize)));
    }

    public async Task<NotaCredito?> ObtenerAsync(long id, CancellationToken ct)
    {
        await using var conexion = conexiones.CreateConnection();
        var fila = await ObtenerRegistroAsync(conexion, null, id, ct);
        if (fila is null) return null;
        var directorio = await DirectorioAsync(ct);
        var tienda = directorio.Restaurantes.FirstOrDefault(tienda => tienda.IdRestaurante == fila.IdRestaurante);
        return tienda is null ? null : Mapear(fila, tienda);
    }

    public Task<NotaCredito?> GuardarAsync(long? id, NotaCreditoCambio cambio, ContextoOperacion actor, CancellationToken ct)
    {
        if (cambio.Documento <= 0) throw new InvalidOperationException("El documento debe ser mayor a cero.");
        if (cambio.MontoTotal == 0) throw new InvalidOperationException("El monto no puede ser cero.");
        return MutarAsync(id, cambio, cambio.Estado, actor, ct);
    }

    public Task<NotaCredito?> CambiarEstadoAsync(long id, int estado, ContextoOperacion actor, CancellationToken ct) =>
        MutarAsync(id, null, estado, actor, ct);

    private async Task<NotaCredito?> MutarAsync(long? id, NotaCreditoCambio? cambio, int estado, ContextoOperacion actor, CancellationToken ct)
    {
        var directorio = await DirectorioAsync(ct);
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(ct);
        var bloqueo = await conexion.ExecuteScalarAsync<int>(new CommandDefinition("""
            DECLARE @Resultado int;
            EXEC @Resultado=sys.sp_getapplock @Resource='finanzas.NotaCreditoLibroVenta',@LockMode='Exclusive',
                @LockOwner='Transaction',@LockTimeout=5000;
            SELECT @Resultado;
            """, transaction: tx, cancellationToken: ct));
        if (bloqueo < 0) throw new InvalidOperationException("Hay otra nota de crédito en proceso. Intenta nuevamente.");

        var anterior = id.HasValue ? await ObtenerRegistroAsync(conexion, tx, id.Value, ct) : null;
        if (id.HasValue && anterior is null) return null;
        var idRestaurante = cambio?.IdRestaurante ?? anterior!.IdRestaurante;
        var tienda = directorio.Restaurantes.FirstOrDefault(tienda => tienda.IdRestaurante == idRestaurante);
        if (tienda is null)
        {
            if (cambio is null) return null;
            throw new InvalidOperationException("La tienda seleccionada no existe.");
        }

        if (cambio is null)
        {
            await conexion.ExecuteAsync(new CommandDefinition($"""
                UPDATE {Tabla} SET estado=@Estado,modificadoPor=@UsuarioId,fechaModificado=GETUTCDATE()
                WHERE idNotaCreditoLibroVenta=@Id;
                """, new { Id = id, Estado = estado, actor.UsuarioId }, tx, cancellationToken: ct));
        }
        else
        {
            var entrada = new DynamicParameters(new { Id = id, IdRestaurante = idRestaurante, Serie = $"NC{tienda.CodigoRestaurante:D3}",
                cambio.Documento, Monto = -Math.Abs(cambio.MontoTotal), Estado = estado, actor.UsuarioId });
            entrada.Add("Fecha", cambio.FechaOperacion.Date, DbType.Date);
            try
            {
                id = await conexion.ExecuteScalarAsync<long>(new CommandDefinition("""
                    IF @Id IS NULL
                    BEGIN
                        INSERT finanzas.NotaCreditoLibroVenta (idRestaurante,fechaOperacion,serieDocumento,documentoReferencia,
                            correlativoDesde,correlativoHasta,totalDocumentos,montoTotal,estado,creadoPor,fechaCreado)
                        VALUES (@IdRestaurante,@Fecha,@Serie,@Documento,1,1,1,@Monto,@Estado,@UsuarioId,GETUTCDATE());
                        SELECT CONVERT(bigint,SCOPE_IDENTITY());
                    END
                    ELSE
                    BEGIN
                        UPDATE finanzas.NotaCreditoLibroVenta SET idRestaurante=@IdRestaurante,fechaOperacion=@Fecha,
                            serieDocumento=@Serie,documentoReferencia=@Documento,correlativoDesde=1,correlativoHasta=1,
                            totalDocumentos=1,montoTotal=@Monto,estado=@Estado,modificadoPor=@UsuarioId,fechaModificado=GETUTCDATE()
                        WHERE idNotaCreditoLibroVenta=@Id;
                        SELECT @Id;
                    END;
                    """, entrada, tx, cancellationToken: ct));
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                throw new InvalidOperationException("Ya existe una nota de crédito para esa tienda, fecha y documento.", ex);
            }

            await conexion.ExecuteAsync(new CommandDefinition("""
                WITH ordenadas AS (
                    SELECT idNotaCreditoLibroVenta,
                        SUM(totalDocumentos) OVER(PARTITION BY idRestaurante ORDER BY fechaOperacion,idNotaCreditoLibroVenta
                            ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS acumulado
                    FROM finanzas.NotaCreditoLibroVenta
                    WHERE idRestaurante IN (@Tienda,@Anterior)
                )
                UPDATE n SET correlativoDesde=o.acumulado-n.totalDocumentos+1,correlativoHasta=o.acumulado
                FROM finanzas.NotaCreditoLibroVenta n JOIN ordenadas o ON o.idNotaCreditoLibroVenta=n.idNotaCreditoLibroVenta;
                """, new { Tienda = idRestaurante, Anterior = anterior?.IdRestaurante }, tx, cancellationToken: ct));
        }

        var guardado = await ObtenerRegistroAsync(conexion, tx, id!.Value, ct) ?? throw new InvalidOperationException("No se pudo guardar la nota.");
        var (accion, detalle) = cambio is null
            ? (estado == 1 ? ("ACTIVAR", "activada") : ("DESACTIVAR", "desactivada"))
            : anterior is null ? ("CREAR", "creada") : ("ACTUALIZAR", "actualizada");
        await AuditoriaFinancieraSql.RegistrarAsync(conexion, tx, actor, "FINANZAS", "NOTA_CREDITO_LIBRO_VENTAS",
            id.Value.ToString(CultureInfo.InvariantCulture), accion, $"Nota de crédito para Libro de Ventas {detalle}.",
            guardado, ct, anterior);
        await tx.CommitAsync(ct);
        return Mapear(guardado, tienda);
    }

    private static Task<Registro?> ObtenerRegistroAsync(DbConnection conexion, DbTransaction? tx, long id, CancellationToken ct) =>
        conexion.QuerySingleOrDefaultAsync<Registro>(new CommandDefinition($"""
            SELECT {Columnas} FROM {Tabla} n WHERE n.idNotaCreditoLibroVenta=@Id;
            """, new { Id = id }, tx, cancellationToken: ct));

    private async Task<Directorio> DirectorioAsync(CancellationToken ct)
    {
        var directorio = await administracion.GetAsync<Directorio>("api/internal/finanzas/conciliacion", ct);
        return directorio is { Restaurantes: not null, Municipios: not null, Departamentos: not null } ? directorio
            : throw new ExternalServiceUnavailableException("Administración no devolvió el catálogo de restaurantes.");
    }

    private static decimal? LeerMonto(string? texto) =>
        decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var importe)
        || decimal.TryParse(texto, NumberStyles.Number, CultureInfo.CurrentCulture, out importe) ? Math.Abs(importe) : null;

    private static NotaCredito Mapear(Registro nota, Restaurante tienda) =>
        new(nota.IdNotaCreditoLibroVenta, nota.IdRestaurante, tienda.CodigoRestaurante, tienda.Nombre, nota.FechaOperacion,
            nota.SerieDocumento, nota.DocumentoReferencia, Math.Abs(nota.MontoTotal), nota.Estado);
}
