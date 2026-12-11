using System.Data;
using Dapper;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

internal sealed partial class ChequesSql
{
    public async Task<CatalogoPagina<ReporteParcialBodega>> ReportesParcialesAsync(ConsultaReportesParciales consulta,
        int usuario, bool consultaGlobal, bool exportacionGlobal, bool operador, CancellationToken ct)
    {
        var referencias = await ReferenciasAsync(ct);
        var parametros = Parametros(consulta.Page, consulta.PageSize, consulta.SearchTerm?.Trim(), referencias);
        parametros.Add("EstadoRevision", consulta.EstadoRevision ?? "TODOS");
        parametros.Add("FechaFacturaInicio", consulta.FechaFacturaInicio?.Date, DbType.Date);
        parametros.Add("FechaFacturaFin", consulta.FechaFacturaFin?.Date, DbType.Date);
        parametros.Add("NombreLiquidador", consulta.NombreLiquidador == "TODOS" ? null : consulta.NombreLiquidador?.Trim());
        parametros.Add("IdDepartamento", consulta.IdDepartamento, DbType.Int32);
        parametros.Add("UsuarioActual", usuario);
        parametros.Add("ConsultaGlobal", consultaGlobal);
        parametros.Add("ExportacionGlobal", exportacionGlobal);
        parametros.Add("Operador", operador);

        await using var conexion = conexiones.CreateConnection();
        using var resultados = await conexion.QueryMultipleAsync(new CommandDefinition(SqlReporteParciales, parametros, cancellationToken: ct));
        var items = (await resultados.ReadAsync<ReporteParcialBodega>()).AsList();
        var pagina = await resultados.ReadSingleAsync<Paginacion>();
        return new(items, pagina.Page, pagina.PageSize, pagina.TotalCount, pagina.TotalPages);
    }

    private const string SqlReporteParciales = """
        SET NOCOUNT ON;

        WITH Facturas AS (
            SELECT c.idCheque, c.numeroCheque, ISNULL(l.numeroParcial, 1) AS numeroParcial,
                b.codigoBanco, b.nombre AS nombreBanco, u.nombre AS nombreOperador, ubi.nombre AS nombreUbicacion,
                c.idUsuarioAsignado, c.idEstado AS estadoCheque, l.fechaCreado, d.monto,
                COALESCE(d.montoAprobado, d.monto) AS montoAprobado, d.nombreLiquidador, d.idDepartamento,
                CONVERT(date, COALESCE(f.fechaEmision, r.fechaEmision, d.fechaGasto)) AS fechaFactura,
                CASE WHEN l.idEstadoActual IN (1005, 1011) AND d.idEstadoDetalle IN (1103, 1105) THEN 1 ELSE 0 END AS aprobada,
                CASE WHEN l.idEstadoActual IN (1002, 1006) OR d.idEstadoDetalle IN (1102, 1104, 1106) THEN 1 ELSE 0 END AS rechazada
            FROM finanzas.Cheque c
            JOIN finanzas.TipoLiquidacion t ON t.idTipoLiquidacion = c.idTipoLiquidacion
            JOIN finanzas.Liquidacion l ON l.idCheque = c.idCheque AND l.idTipoLiquidacion = c.idTipoLiquidacion
            JOIN finanzas.LiquidacionDetalle d ON d.idLiquidacion = l.idLiquidacion
            JOIN OPENJSON(@AdministracionJson, '$.Usuario') WITH (idUsuario int, nombre nvarchar(200)) u ON u.idUsuario = c.idUsuarioAsignado
            LEFT JOIN OPENJSON(@AdministracionJson, '$.Banco') WITH (idBanco int, codigoBanco nvarchar(20), nombre nvarchar(200)) b ON b.idBanco = c.idBanco
            LEFT JOIN OPENJSON(@AdministracionJson, '$.Ubicacion') WITH (idUbicacion int, nombre nvarchar(200)) ubi ON ubi.idUbicacion = c.idUbicacion
            LEFT JOIN finanzas.FacturaSat f ON f.idFacturaSat = d.idFacturaSat
            LEFT JOIN finanzas.DocumentoNoFiscal r ON r.idDocumentoNoFiscal = d.idDocumentoNoFiscal
            WHERE t.codigo = 'VIATICO_BODEGA' AND (@ConsultaGlobal = 1 OR c.idUsuarioAsignado = @UsuarioActual)
        )
        SELECT idCheque, numeroCheque, numeroParcial, codigoBanco, nombreBanco, nombreOperador, nombreUbicacion,
            idUsuarioAsignado, estadoCheque, COUNT(*) AS cantidadFacturas, SUM(monto) AS montoRegistrado,
            SUM(CASE WHEN aprobada = 1 THEN montoAprobado ELSE 0 END) AS aprobadoFinanzas,
            SUM(CASE WHEN aprobada = 0 AND rechazada = 0 THEN 1 ELSE 0 END) AS pendientesRevision,
            MAX(fechaCreado) AS fechaUltimoRegistro
        INTO #Parciales
        FROM Facturas
        GROUP BY idCheque, numeroCheque, numeroParcial, codigoBanco, nombreBanco, nombreOperador, nombreUbicacion, idUsuarioAsignado, estadoCheque
        HAVING MAX(CASE WHEN
              (NULLIF(@SearchTerm, '') IS NULL OR CHARINDEX(LOWER(@SearchTerm), LOWER(numeroCheque)) > 0
                OR CHARINDEX(LOWER(@SearchTerm), LOWER(nombreOperador)) > 0
                OR CHARINDEX(LOWER(@SearchTerm), LOWER(nombreBanco)) > 0
                OR CHARINDEX(LOWER(@SearchTerm), LOWER(nombreUbicacion)) > 0)
              AND (@FechaFacturaInicio IS NULL OR fechaFactura >= @FechaFacturaInicio)
              AND (@FechaFacturaFin IS NULL OR fechaFactura <= @FechaFacturaFin)
              AND (@IdDepartamento IS NULL OR idDepartamento = @IdDepartamento)
              AND (NULLIF(@NombreLiquidador, '') IS NULL OR nombreLiquidador = @NombreLiquidador)
            THEN 1 ELSE 0 END) = 1;

        DELETE FROM #Parciales WHERE (@EstadoRevision = 'PENDIENTE_REVISION' AND pendientesRevision = 0)
            OR (@EstadoRevision = 'REVISION_FINALIZADA' AND pendientesRevision > 0);

        DECLARE @TotalCount int = (SELECT COUNT(*) FROM #Parciales);
        DECLARE @TotalPages int = CASE WHEN @TotalCount = 0 THEN 1 ELSE (@TotalCount - 1) / @PageSize + 1 END;
        IF @Page > @TotalPages SET @Page = @TotalPages;

        SELECT idCheque, numeroCheque, numeroParcial, codigoBanco, nombreBanco, nombreOperador, nombreUbicacion,
            cantidadFacturas, montoRegistrado, aprobadoFinanzas, pendientesRevision,
            CAST(CASE WHEN estadoCheque IN (1204, 1205) OR EXISTS (
                SELECT 1 FROM finanzas.LiquidacionAuditoria a
                WHERE a.tablaAfectada = 'Cheque' AND a.accion = 'FINALIZAR_PARCIAL_VB'
                  AND a.idRegistroAfectado = CONVERT(varchar(20), p.idCheque)
                  AND TRY_CONVERT(int, JSON_VALUE(CASE WHEN ISJSON(a.detalleJson) = 1 THEN a.detalleJson END, '$.numeroParcial')) = p.numeroParcial
            ) THEN 1 ELSE 0 END AS bit) AS capturaFinalizada,
            DATEADD(hour, -6, fechaUltimoRegistro) AS fechaUltimoRegistro,
            CAST(CASE WHEN @ExportacionGlobal = 1 OR (@Operador = 1 AND idUsuarioAsignado = @UsuarioActual)
                THEN 1 ELSE 0 END AS bit) AS puedeExportar
        FROM #Parciales p
        ORDER BY fechaUltimoRegistro DESC, idCheque DESC, numeroParcial DESC
        OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;

        SELECT @TotalCount AS totalCount, @Page AS page, @PageSize AS pageSize, @TotalPages AS totalPages;
        """;
}
