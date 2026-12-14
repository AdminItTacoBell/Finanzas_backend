using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;

namespace Finanzas.Infrastructure.Reportes;

internal sealed class ReportesSobresSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient administracion,
    ICatalogoProductos productos) : IReportesSobres
{
    private const decimal AnulacionesThreshold = 0.50m;
    private const decimal CancelacionesThreshold = 3.10m;
    private const decimal DescuentoEmpleadoThreshold = 2.10m;
    private const decimal FreeThreshold = 2.00m;
    private const decimal SobranteThreshold = 10.00m;
    private const decimal FaltanteThreshold = 10.00m;
    private const int DeadlockRetryCount = 3;
    private const int DeadlockRetryDelayMilliseconds = 250;
    private const string DescuadreAlertKey = "Descuadre";
    private const string SobreDuplicadoAlertKey = "Sobre duplicado";

    private const string Catalogo = "finanzas.GetReporteSobresCatalogoCargaApi";
    private const string DetalleGeneral = "finanzas.GetReporteSobreGeneralApi";
    private const string DetalleCajero = "finanzas.GetReporteSobreCajerosApi";
    private const string Descuadre = "finanzas.GetReporteSobreDescuadreApi";

    private static string NormalizeIncidentLabel(string value)
    {
        var normalizedValue = value.Trim().ToUpperInvariant();

        if (normalizedValue.Contains("VOID"))
        {
            return "Cancelaciones";
        }

        if (normalizedValue.Contains("ANULADA") || normalizedValue.Contains("ANULADO"))
        {
            return "Anulaciones";
        }

        return value;
    }

    public async Task<ReporteSobreCatalogoResponse> GetSobresCatalogoAsync(DateTime fechaInicio, DateTime fechaFin, int page, int pageSize,
        IReadOnlyCollection<int> idsRestaurante, IReadOnlyCollection<string>? tiposAlerta,
        CancellationToken cancellationToken, bool cargarTodos)
    {
        return await ExecuteWithDeadlockRetryAsync(async () =>
        {
            var normalizedStartDate = fechaInicio.Date;
            var normalizedEndDate = fechaFin.Date;
            var normalizedPage = page <= 0 ? 1 : page;
            var normalizedPageSize = pageSize switch
            {
                20 => 20,
                50 => 50,
                100 => 100,
                _ => 10,
            };

            // Un alcance vacio nunca debe abrir conexion ni buscar todas las tiendas.
            if (idsRestaurante.Count == 0)
            {
                return new ReporteSobreCatalogoResponse(normalizedStartDate, normalizedEndDate,
                    0, 0, 0, 0m, 0m, 0m, normalizedPage, normalizedPageSize, 0, 0, []);
            }

            await using var connection = conexiones.CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = Catalogo;
            command.CommandType = CommandType.StoredProcedure;
            command.CommandTimeout = 180;

            var parametros = await ConReferenciasAsync(Catalogo,
                ParametrosRango(normalizedStartDate, normalizedEndDate, idsRestaurante),
                null, cancellationToken);
            foreach (var parameter in parametros)
            {
                command.Parameters.Add(parameter);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var baseRows = new List<SobreCatalogBaseRow>();
            while (await reader.ReadAsync(cancellationToken))
            {
                baseRows.Add(new SobreCatalogBaseRow(
                    reader.IsDBNull(reader.GetOrdinal("idSobre")) ? null : reader.GetInt32(reader.GetOrdinal("idSobre")),
                    reader.IsDBNull(reader.GetOrdinal("idCierreRestaurante")) ? null : reader.GetInt32(reader.GetOrdinal("idCierreRestaurante")),
                    reader.IsDBNull(reader.GetOrdinal("idEstadoSobre")) ? null : reader.GetInt32(reader.GetOrdinal("idEstadoSobre")),
                    reader.GetString(reader.GetOrdinal("estadoSobre")),
                    reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                    reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                    reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                    reader.GetDateTime(reader.GetOrdinal("fechaOperacion")).Date,
                    reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                    reader.GetDecimal(reader.GetOrdinal("ventaTotal")),
                    reader.GetDecimal(reader.GetOrdinal("ticketPromedio")),
                    reader.GetDecimal(reader.GetOrdinal("ventaNeta")),
                    reader.GetInt32(reader.GetOrdinal("cantDepositos")),
                    reader.GetDecimal(reader.GetOrdinal("totalDepositos")),
                    reader.GetInt32(reader.GetOrdinal("cantidadCierres"))));
            }

            var ventasPorTiendaFecha = baseRows
                .GroupBy(row => (row.IdRestaurante, row.FechaOperacion))
                .ToDictionary(group => group.Key, group => group.First().VentaTotal);
            var alertRowsByKey = new Dictionary<string, IReadOnlyList<ReporteSobreAlertaResponse>>();
            if (await reader.NextResultAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    var idRestaurante = reader.GetInt32(reader.GetOrdinal("idRestaurante"));
                    var fechaOperacion = reader.GetDateTime(reader.GetOrdinal("fechaOperacion")).Date;
                    var ventaBase = ventasPorTiendaFecha.GetValueOrDefault((idRestaurante, fechaOperacion));

                    var alertRows = new List<ReporteSobreAlertaResponse>();
                    var totalAnulaciones = reader.GetDecimal(reader.GetOrdinal("totalAnulaciones"));
                    var totalCancelaciones = reader.GetDecimal(reader.GetOrdinal("totalCancelaciones"));
                    var totalDescuentosEmpleado = reader.GetDecimal(reader.GetOrdinal("totalDescuentosEmpleado"));
                    var totalFree = reader.GetDecimal(reader.GetOrdinal("totalFree"));
                    var totalSobrante = reader.GetDecimal(reader.GetOrdinal("totalSobrante"));
                    var totalFaltante = reader.GetDecimal(reader.GetOrdinal("totalFaltante"));

                    var porcentajeAnulaciones = GetPercentage(totalAnulaciones, ventaBase);
                    var porcentajeCancelaciones = GetPercentage(totalCancelaciones, ventaBase);
                    var porcentajeDescuentosEmpleado = GetPercentage(totalDescuentosEmpleado, ventaBase);
                    var porcentajeFree = GetPercentage(totalFree, ventaBase);

                    AddPercentageAlert(alertRows, "Anulaciones", porcentajeAnulaciones, AnulacionesThreshold, porcentajeAnulaciones > AnulacionesThreshold);
                    AddPercentageAlert(alertRows, "Cancelaciones", porcentajeCancelaciones, CancelacionesThreshold, porcentajeCancelaciones > CancelacionesThreshold);
                    AddPercentageAlert(alertRows, "Descuento Empleado", porcentajeDescuentosEmpleado, DescuentoEmpleadoThreshold, porcentajeDescuentosEmpleado > DescuentoEmpleadoThreshold);
                    AddPercentageAlert(alertRows, "Free", porcentajeFree, FreeThreshold, porcentajeFree > FreeThreshold);
                    AddPercentageAlert(alertRows, "Sobrante", totalSobrante, SobranteThreshold, totalSobrante >= SobranteThreshold, false);
                    AddPercentageAlert(alertRows, "Faltante", totalFaltante, FaltanteThreshold, totalFaltante >= FaltanteThreshold, false);

                    alertRowsByKey[BuildSobreCatalogKey(idRestaurante, fechaOperacion)] = alertRows;
                }
            }

            var mismatchClosureIds = new HashSet<int>();
            if (await reader.NextResultAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (!reader.GetBoolean(reader.GetOrdinal("tieneDescuadre")))
                    {
                        continue;
                    }

                    mismatchClosureIds.Add(reader.GetInt32(reader.GetOrdinal("idCierreRestaurante")));
                }
            }

            var orderedRows = baseRows
                .Select(row =>
                {
                    var rowKey = BuildSobreCatalogKey(row.IdRestaurante, row.FechaOperacion);
                    return new ReporteSobreCatalogoFilaResponse(
                        row.IdSobre,
                        row.IdCierreRestaurante,
                        row.IdEstadoSobre,
                        row.EstadoSobre,
                        row.IdRestaurante,
                        row.CodigoRestaurante,
                        row.NombreRestaurante,
                        row.FechaOperacion,
                        row.TotalTransacciones,
                        row.VentaTotal,
                        row.TicketPromedio,
                        row.VentaNeta,
                        row.CantDepositos,
                        row.TotalDepositos,
                        row.CantidadCierres,
                        row.IdCierreRestaurante.HasValue && mismatchClosureIds.Contains(row.IdCierreRestaurante.Value),
                        alertRowsByKey.TryGetValue(rowKey, out var alertRows) ? alertRows : []);
                })
                .OrderBy(x => x.CodigoRestaurante)
                .ThenBy(x => x.FechaOperacion)
                .ToList();

            var tipoAlertaFiltro = tiposAlerta?.Where(tipo => !string.IsNullOrWhiteSpace(tipo)).ToArray() ?? [];
            var visibleRows = tipoAlertaFiltro.Length == 0
                ? orderedRows
                : orderedRows.Where(x =>
                    (tipoAlertaFiltro.Contains(DescuadreAlertKey, StringComparer.OrdinalIgnoreCase) && x.TieneDescuadre)
                    || (tipoAlertaFiltro.Contains(SobreDuplicadoAlertKey, StringComparer.OrdinalIgnoreCase) && x.CantidadCierres > 1)
                    || x.Alertas.Any(alerta => tipoAlertaFiltro.Contains(alerta.Tipo, StringComparer.OrdinalIgnoreCase)))
                .ToList();

            var totalCount = visibleRows.Count;
            if (cargarTodos)
            {
                normalizedPage = 1;
                normalizedPageSize = Math.Max(totalCount, 1);
            }
            var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)normalizedPageSize);
            var pagedRows = cargarTodos ? visibleRows : visibleRows
                .Skip((normalizedPage - 1) * normalizedPageSize)
                .Take(normalizedPageSize)
                .ToList();

            return new ReporteSobreCatalogoResponse(
                normalizedStartDate,
                normalizedEndDate,
                visibleRows.Select(x => x.IdRestaurante).Distinct().Count(),
                visibleRows.Count,
                visibleRows.Sum(x => x.TotalTransacciones),
                visibleRows.Sum(x => x.VentaTotal),
                visibleRows.Sum(x => x.VentaNeta),
                visibleRows.Sum(x => x.TotalDepositos),
                normalizedPage,
                normalizedPageSize,
                totalCount,
                totalPages,
                pagedRows);
        }, cancellationToken);
    }

    private static void AddPercentageAlert(
        ICollection<ReporteSobreAlertaResponse> alerts,
        string label,
        decimal currentValue,
        decimal threshold,
        bool shouldAdd,
        bool isPercentage = true)
    {
        if (!shouldAdd)
        {
            return;
        }

        alerts.Add(new ReporteSobreAlertaResponse(label, currentValue, threshold, isPercentage));
    }

    private static string BuildSobreCatalogKey(int idRestaurante, DateTime fechaOperacion)
    {
        return $"{idRestaurante}:{fechaOperacion:yyyyMMdd}";
    }

    private static decimal GetPercentage(decimal value, decimal total)
    {
        if (total <= 0)
        {
            return 0m;
        }

        return Math.Round((value * 100m) / total, 2);
    }

    private static bool IsDeadlock(SqlException exception) => exception.Number == 1205;

    private static async Task<T> ExecuteWithDeadlockRetryAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= DeadlockRetryCount; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (SqlException exception) when (IsDeadlock(exception) && attempt < DeadlockRetryCount)
            {
                await Task.Delay(DeadlockRetryDelayMilliseconds * attempt, cancellationToken);
            }
        }

        return await operation();
    }

    private static SobreDescuadreMetricRow MapSobreDescuadreMetricRow(DbDataReader reader)
        => new(
            reader.GetInt32(reader.GetOrdinal("idCierreRestaurante")),
            reader.GetInt32(reader.GetOrdinal("idRestaurante")),
            reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
            reader.GetString(reader.GetOrdinal("nombreRestaurante")),
            reader.GetDateTime(reader.GetOrdinal("fechaOperacion")).Date,
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("cierreGrossCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("facturaGrossCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("diferenciaGrossCnt"))),
            reader.GetDecimal(reader.GetOrdinal("cierreGrossTot")),
            reader.GetDecimal(reader.GetOrdinal("facturaGrossTot")),
            reader.GetDecimal(reader.GetOrdinal("diferenciaGrossTot")),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("cierreVisaCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("facturaVisaCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("diferenciaVisaCnt"))),
            reader.GetDecimal(reader.GetOrdinal("cierreVisaTot")),
            reader.GetDecimal(reader.GetOrdinal("facturaVisaTot")),
            reader.GetDecimal(reader.GetOrdinal("diferenciaVisaTot")),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("cierreCredoCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("facturaCredoCnt"))),
            Convert.ToInt32(reader.GetValue(reader.GetOrdinal("diferenciaCredoCnt"))),
            reader.GetDecimal(reader.GetOrdinal("cierreCredoTot")),
            reader.GetDecimal(reader.GetOrdinal("facturaCredoTot")),
            reader.GetDecimal(reader.GetOrdinal("diferenciaCredoTot")),
            reader.GetBoolean(reader.GetOrdinal("tieneDescuadre")));

    public async Task<ReporteSobreResponse> GetSobreAsync(int idCierreRestaurante, int? codigoCajero,
        IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        if (idCierreRestaurante <= 0)
        {
            throw new SobreNoDisponibleException("El cierre de restaurante es obligatorio.");
        }

        if (codigoCajero.HasValue && codigoCajero.Value <= 0)
        {
            throw new SobreNoDisponibleException("El punto de venta seleccionado no es valido.");
        }

        var cierreData = await GetCierreRestauranteAsync(idCierreRestaurante, idsRestaurante, cancellationToken);
        if (cierreData is null)
        {
            throw new SobreNoDisponibleException("No existe informacion para el cierre seleccionado.");
        }

        var cierre = cierreData.Value;
        await using var connection = conexiones.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        var storedProcedure = codigoCajero.HasValue
            ? DetalleCajero
            : DetalleGeneral;

        var parametros = await ConReferenciasAsync(storedProcedure,
        [
            new SqlParameter("@idRestaurante", cierre.IdRestaurante),
            new SqlParameter("@fechaOperacion", cierre.FechaOperacion),
            new SqlParameter("@codigoCajero", (object?)codigoCajero ?? DBNull.Value)
            {
                SqlDbType = SqlDbType.Int,
                IsNullable = true,
            }
        ], cierre.IdRestaurante, cancellationToken);

        var report = await ExecuteSobreReportAsync(storedProcedure, connection, cancellationToken, parametros);

        return await EnrichSobreReportAsync(report, codigoCajero, cancellationToken);
    }

    public async Task<ReporteSobreDescuadreResponse> GetSobreDescuadreAsync(int idCierreRestaurante, IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken)
    {
        if (idCierreRestaurante <= 0)
        {
            throw new SobreNoDisponibleException("El cierre de restaurante es obligatorio.");
        }

        var cierreData = await GetCierreRestauranteAsync(idCierreRestaurante, idsRestaurante, cancellationToken);
        if (cierreData is null)
        {
            throw new SobreNoDisponibleException("No existe informacion para el cierre seleccionado.");
        }

        var cierre = cierreData.Value;
        var mismatchParameters = ParametrosRango(cierre.FechaOperacion.Date, cierre.FechaOperacion.Date, [cierre.IdRestaurante])
            .ToList();
        mismatchParameters.Add(new SqlParameter("@idCierreRestaurante", idCierreRestaurante));

        var mismatchRows = await ConsultarDescuadreAsync(mismatchParameters, cierre.IdRestaurante, cancellationToken);

        var mismatch = mismatchRows.FirstOrDefault(x => x.IdCierreRestaurante == idCierreRestaurante);

        if (mismatch is null)
        {
            throw new SobreNoDisponibleException("No existe informacion de descuadre para el cierre seleccionado.");
        }

        return new ReporteSobreDescuadreResponse(
            mismatch.IdRestaurante,
            mismatch.CodigoRestaurante,
            mismatch.NombreRestaurante,
            mismatch.FechaOperacion.Date,
            mismatch.TieneDescuadre,
            [
                new ReporteSobreDescuadreDetalleResponse("Venta total", mismatch.CierreGrossCnt, mismatch.FacturaGrossCnt, mismatch.DiferenciaGrossCnt, mismatch.CierreGrossTot, mismatch.FacturaGrossTot, mismatch.DiferenciaGrossTot),
                new ReporteSobreDescuadreDetalleResponse("Visanet", mismatch.CierreVisaCnt, mismatch.FacturaVisaCnt, mismatch.DiferenciaVisaCnt, mismatch.CierreVisaTot, mismatch.FacturaVisaTot, mismatch.DiferenciaVisaTot),
                new ReporteSobreDescuadreDetalleResponse("Credomatic", mismatch.CierreCredoCnt, mismatch.FacturaCredoCnt, mismatch.DiferenciaCredoCnt, mismatch.CierreCredoTot, mismatch.FacturaCredoTot, mismatch.DiferenciaCredoTot),
            ]);
    }

    public async Task<IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse>> GetSobrePuntosVentaFiltroAsync(int idCierreRestaurante, IReadOnlyCollection<int> idsRestaurante,
        CancellationToken cancellationToken)
    {
        if (idCierreRestaurante <= 0)
        {
            throw new SobreNoDisponibleException("El cierre de restaurante es obligatorio.");
        }

        var cierreData = await GetCierreRestauranteAsync(idCierreRestaurante, idsRestaurante, cancellationToken);
        if (cierreData is null)
        {
            return [];
        }

        var cierre = cierreData.Value;
        return await GetPuntosVentaFiltroAsync(cierre.IdRestaurante, cierre.FechaOperacion.Date, cancellationToken);
    }

    private async Task<IReadOnlyCollection<SqlParameter>> ConReferenciasAsync(string procedimiento,
        IReadOnlyCollection<SqlParameter> parametros, int? idRestaurante, CancellationToken cancellationToken)
    {
        var (vista, catalogos) = procedimiento switch
        {
            Catalogo => ("catalogo", new[] { "restaurantes", "estadosFactura" }),
            DetalleGeneral => ("general", new[] { "restaurantes", "estadosFactura", "tiposPago",
                "bancos", "puntosVenta", "destinos", "tiposPuntoVenta" }),
            DetalleCajero => ("cajero", new[] { "restaurantes", "estadosFactura", "tiposPago", "bancos" }),
            Descuadre => ("descuadre", new[] { "restaurantes" }),
            _ => throw new ArgumentOutOfRangeException(nameof(procedimiento))
        };
        var ruta = $"api/internal/finanzas/sobres/{vista}?incluirProductos=false";
        if (idRestaurante.HasValue)
            ruta += $"&idRestaurante={idRestaurante.Value}";

        var referencias = await administracion.GetAsync<JsonObject>(ruta, cancellationToken);
        if (referencias is null || catalogos.Any(catalogo => referencias[catalogo] is not JsonArray))
            throw new ExternalServiceUnavailableException("Administración no devolvió las referencias del sobre.");

        if (procedimiento == DetalleGeneral)
            referencias["productos"] = System.Text.Json.JsonSerializer.SerializeToNode(
                (await productos.ConsultarAsync(new(), cancellationToken))
                .Select(p => new { idProducto = p.IdProducto, nombre = p.Nombre, codigo = p.Codigo }));

        return [.. parametros, new SqlParameter("@ReferenciasSobresJson", SqlDbType.NVarChar, -1)
            { Value = referencias.ToJsonString() }];
    }

    private async Task<IReadOnlyList<SobreDescuadreMetricRow>> ConsultarDescuadreAsync(
        IReadOnlyCollection<SqlParameter> parametros, int idRestaurante, CancellationToken cancellationToken)
    {
        var referencias = await ConReferenciasAsync(Descuadre, parametros, idRestaurante, cancellationToken);
        await using var connection = conexiones.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = Descuadre;
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 180;
        foreach (var referencia in referencias)
            command.Parameters.Add(referencia);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var filas = new List<SobreDescuadreMetricRow>();
        while (await reader.ReadAsync(cancellationToken))
            filas.Add(MapSobreDescuadreMetricRow(reader));
        return filas;
    }

    private static IReadOnlyCollection<SqlParameter> ParametrosRango(DateTime desde, DateTime hasta,
        IReadOnlyCollection<int> idsRestaurante) =>
        [
            new("@fechaInicio", SqlDbType.Date) { Value = desde.Date },
            new("@fechaFin", SqlDbType.Date) { Value = hasta.Date },
            new("@idsRestaurante", SqlDbType.NVarChar, -1) { Value = string.Join(",", idsRestaurante) },
        ];

    private static async Task<ReporteSobreResponse> ExecuteSobreReportAsync(
        string storedProcedure,
        DbConnection connection,
        CancellationToken cancellationToken,
        IReadOnlyCollection<SqlParameter> parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = storedProcedure;
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = 180;

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        ReporteSobreResumenResponse? resumen = null;
        var tiposPago = new List<ReporteSobreTipoPagoResponse>();
        var destinos = new List<ReporteSobreDestinoResponse>();
        var incidencias = new List<ReporteSobreIncidenciaResponse>();
        var depositos = new List<ReporteSobreDepositoResponse>();
        var ventasPorCajaRegistradora = new List<ReporteSobreCajaRegistradoraResponse>();
        var puntosVenta = new List<ReporteSobrePuntoVentaResponse>();
        var productos = new List<ReporteSobreProductoResponse>();

        while (await reader.ReadAsync(cancellationToken))
        {
            resumen = new ReporteSobreResumenResponse(
                reader.IsDBNull(reader.GetOrdinal("idSobre")) ? null : reader.GetInt32(reader.GetOrdinal("idSobre")),
                reader.IsDBNull(reader.GetOrdinal("idCierreRestaurante")) ? null : reader.GetInt32(reader.GetOrdinal("idCierreRestaurante")),
                reader.IsDBNull(reader.GetOrdinal("idEstadoSobre")) ? null : reader.GetInt32(reader.GetOrdinal("idEstadoSobre")),
                reader.IsDBNull(reader.GetOrdinal("estadoSobre")) ? null : reader.GetString(reader.GetOrdinal("estadoSobre")),
                reader.IsDBNull(reader.GetOrdinal("validadoPor")) ? null : reader.GetInt32(reader.GetOrdinal("validadoPor")),
                reader.IsDBNull(reader.GetOrdinal("fechaValidado")) ? null : reader.GetDateTime(reader.GetOrdinal("fechaValidado")),
                reader.IsDBNull(reader.GetOrdinal("observacionValidacion")) ? null : reader.GetString(reader.GetOrdinal("observacionValidacion")),
                reader.IsDBNull(reader.GetOrdinal("cerradoPor")) ? null : reader.GetInt32(reader.GetOrdinal("cerradoPor")),
                reader.IsDBNull(reader.GetOrdinal("fechaCerrado")) ? null : reader.GetDateTime(reader.GetOrdinal("fechaCerrado")),
                reader.IsDBNull(reader.GetOrdinal("observacionCierre")) ? null : reader.GetString(reader.GetOrdinal("observacionCierre")),
                reader.GetInt32(reader.GetOrdinal("idRestaurante")),
                reader.GetInt32(reader.GetOrdinal("codigoRestaurante")),
                reader.GetString(reader.GetOrdinal("nombreRestaurante")),
                reader.GetDateTime(reader.GetOrdinal("fechaOperacion")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal")),
                reader.GetDecimal(reader.GetOrdinal("gaveta")),
                reader.GetDecimal(reader.GetOrdinal("ticketPromedio")),
                reader.GetDecimal(reader.GetOrdinal("ventaNeta")),
                reader.GetInt32(reader.GetOrdinal("freeCnt")),
                reader.GetDecimal(reader.GetOrdinal("freeTot")),
                reader.GetInt32(reader.GetOrdinal("desctoCnt")),
                reader.GetDecimal(reader.GetOrdinal("desctoTot")),
                reader.GetInt32(reader.GetOrdinal("cantDepositos")),
                reader.GetDecimal(reader.GetOrdinal("totalDepositos")));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            tiposPago.Add(new ReporteSobreTipoPagoResponse(
                reader.GetInt32(reader.GetOrdinal("idTipoPago")),
                reader.GetString(reader.GetOrdinal("tipoPago")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("montoTotal"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            destinos.Add(new ReporteSobreDestinoResponse(
                reader.GetInt32(reader.GetOrdinal("idDestino")),
                reader.GetString(reader.GetOrdinal("destino")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal")),
                reader.GetDecimal(reader.GetOrdinal("ventaNeta")),
                reader.GetDecimal(reader.GetOrdinal("porcentajeTransacciones"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            incidencias.Add(new ReporteSobreIncidenciaResponse(
                reader.GetInt32(reader.GetOrdinal("idEstadoFactura")),
                reader.GetString(reader.GetOrdinal("estadoFactura")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("montoTotal"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            depositos.Add(new ReporteSobreDepositoResponse(
                reader.GetInt32(reader.GetOrdinal("idDeposito")),
                reader.IsDBNull(reader.GetOrdinal("noDepo")) ? null : reader.GetInt32(reader.GetOrdinal("noDepo")),
                reader.IsDBNull(reader.GetOrdinal("boleta1")) ? null : reader.GetString(reader.GetOrdinal("boleta1")),
                reader.IsDBNull(reader.GetOrdinal("boleta2")) ? null : reader.GetString(reader.GetOrdinal("boleta2")),
                reader.IsDBNull(reader.GetOrdinal("bolsa")) ? null : reader.GetString(reader.GetOrdinal("bolsa")),
                reader.IsDBNull(reader.GetOrdinal("nombreCajero")) ? null : reader.GetString(reader.GetOrdinal("nombreCajero")),
                reader.IsDBNull(reader.GetOrdinal("banco")) ? null : reader.GetString(reader.GetOrdinal("banco")),
                reader.GetDecimal(reader.GetOrdinal("deposito")),
                reader.GetDecimal(reader.GetOrdinal("efectivo")),
                reader.GetDecimal(reader.GetOrdinal("credomatic")),
                reader.GetDecimal(reader.GetOrdinal("visanet")),
                reader.GetDecimal(reader.GetOrdinal("sobrante")),
                reader.GetDecimal(reader.GetOrdinal("faltante"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            puntosVenta.Add(new ReporteSobrePuntoVentaResponse(
                reader.GetInt32(reader.GetOrdinal("idPuntoVenta")),
                reader.GetInt32(reader.GetOrdinal("noPuntoVenta")),
                reader.GetString(reader.GetOrdinal("tipoPuntoVenta")),
                reader.IsDBNull(reader.GetOrdinal("noFacturaInicio")) ? null : reader.GetInt64(reader.GetOrdinal("noFacturaInicio")),
                reader.IsDBNull(reader.GetOrdinal("noFacturaFin")) ? null : reader.GetInt64(reader.GetOrdinal("noFacturaFin")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("ventaTotal"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ventasPorCajaRegistradora.Add(new ReporteSobreCajaRegistradoraResponse(
                reader.GetInt32(reader.GetOrdinal("idPuntoVenta")),
                reader.GetInt32(reader.GetOrdinal("noPuntoVenta")),
                reader.GetString(reader.GetOrdinal("cajaRegistradora")),
                reader.GetInt32(reader.GetOrdinal("totalTransacciones")),
                reader.GetDecimal(reader.GetOrdinal("totalDevoluciones")),
                reader.GetDecimal(reader.GetOrdinal("totalVenta"))));
        }

        await reader.NextResultAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            productos.Add(new ReporteSobreProductoResponse(
                reader.GetInt32(reader.GetOrdinal("idProducto")),
                reader.GetInt32(reader.GetOrdinal("codigoProducto")),
                reader.GetString(reader.GetOrdinal("nombreProducto")),
                reader.GetInt32(reader.GetOrdinal("cantidad")),
                reader.GetDecimal(reader.GetOrdinal("montoTotal")),
                reader.GetDecimal(reader.GetOrdinal("porcentajeVenta"))));
        }

        if (resumen is null)
        {
            throw new SobreNoDisponibleException("No existe informacion para el cierre seleccionado.");
        }

        return new ReporteSobreResponse(resumen, tiposPago, destinos, incidencias, depositos, ventasPorCajaRegistradora, puntosVenta, productos, [], null);
    }

    private async Task<ReporteSobreResponse> EnrichSobreReportAsync(ReporteSobreResponse report, int? codigoCajero, CancellationToken cancellationToken)
    {
        var puntosVentaFiltro = await GetPuntosVentaFiltroAsync(report.Resumen.IdRestaurante, report.Resumen.FechaOperacion.Date, cancellationToken);

        var puntoVentaSeleccionado = codigoCajero.HasValue
            ? puntosVentaFiltro.FirstOrDefault(x => x.CodigoCajero == codigoCajero.Value)
            : null;

        if (codigoCajero.HasValue && puntoVentaSeleccionado is null)
        {
            throw new SobreNoDisponibleException("El punto de venta seleccionado no existe para la fecha operativa del reporte.");
        }

        return report with
        {
            PuntosVentaFiltro = puntosVentaFiltro,
            PuntoVentaSeleccionado = puntoVentaSeleccionado,
        };
    }

    private async Task<IReadOnlyList<ReporteSobrePuntoVentaFiltroResponse>> GetPuntosVentaFiltroAsync(int idRestaurante, DateTime fechaOperacion, CancellationToken cancellationToken)
    {
        var inicio = fechaOperacion.Date;
        var fin = inicio.AddDays(1);
        await using var connection = conexiones.CreateConnection();
        const string sql = """
            SELECT codigoCajero, nombreCajero COLLATE Latin1_General_100_BIN2 AS nombreCajero
            FROM finanzas.Factura
            WHERE idRestaurante=@idRestaurante AND estado=1 AND codigoCajero IS NOT NULL
              AND fecha >= @inicio AND fecha < @fin
            UNION
            SELECT codigoCajero, nombreCajero COLLATE Latin1_General_100_BIN2
            FROM finanzas.Factura
            WHERE idRestaurante=@idRestaurante AND estado=1 AND codigoCajero IS NOT NULL
              AND bussinesDay >= @inicio AND bussinesDay < @fin
              AND (fecha < @inicio OR fecha >= @fin);
            """;
        var options = await connection.QueryAsync<CajeroSobreRow>(
            new CommandDefinition(sql, new { idRestaurante, inicio, fin }, commandTimeout: 180,
                cancellationToken: cancellationToken));

        return options
            .Select(x => new ReporteSobrePuntoVentaFiltroResponse(
                x.CodigoCajero,
                string.IsNullOrWhiteSpace(x.NombreCajero) ? "Sin nombre" : x.NombreCajero.Trim()))
            .Distinct()
            .OrderBy(x => x.CodigoCajero)
            .ThenBy(x => x.NombrePuntoVenta)
            .ToList();
    }

    private async Task<(int IdRestaurante, DateTime FechaOperacion)?> GetCierreRestauranteAsync(
        int idCierreRestaurante, IReadOnlyCollection<int> idsRestaurante, CancellationToken cancellationToken)
    {
        if (idsRestaurante.Count == 0)
            return null;

        await using var connection = conexiones.CreateConnection();
        const string sql = """
            SELECT idRestaurante, fecha FROM finanzas.CierreRestaurante
            WHERE estado=1 AND idCierreRestaurante=@idCierreRestaurante
              AND EXISTS (SELECT 1 FROM STRING_SPLIT(@alcance, ',')
                          WHERE TRY_CONVERT(int, value)=idRestaurante);
            """;
        var cierre = await connection.QuerySingleOrDefaultAsync<CierreSobreRow>(
            new CommandDefinition(sql, new { idCierreRestaurante, alcance = string.Join(",", idsRestaurante) },
                cancellationToken: cancellationToken));
        return cierre is null ? null : (cierre.IdRestaurante, cierre.Fecha.Date);
    }

    private sealed class CajeroSobreRow
    {
        public int CodigoCajero { get; init; }
        public string? NombreCajero { get; init; }
    }

    private sealed class CierreSobreRow
    {
        public int IdRestaurante { get; init; }
        public DateTime Fecha { get; init; }
    }

    private sealed record SobreDescuadreMetricRow(
        int IdCierreRestaurante,
        int IdRestaurante,
        int CodigoRestaurante,
        string NombreRestaurante,
        DateTime FechaOperacion,
        int CierreGrossCnt,
        int FacturaGrossCnt,
        int DiferenciaGrossCnt,
        decimal CierreGrossTot,
        decimal FacturaGrossTot,
        decimal DiferenciaGrossTot,
        int CierreVisaCnt,
        int FacturaVisaCnt,
        int DiferenciaVisaCnt,
        decimal CierreVisaTot,
        decimal FacturaVisaTot,
        decimal DiferenciaVisaTot,
        int CierreCredoCnt,
        int FacturaCredoCnt,
        int DiferenciaCredoCnt,
        decimal CierreCredoTot,
        decimal FacturaCredoTot,
        decimal DiferenciaCredoTot,
        bool TieneDescuadre);

    private sealed record SobreCatalogBaseRow(
        int? IdSobre,
        int? IdCierreRestaurante,
        int? IdEstadoSobre,
        string EstadoSobre,
        int IdRestaurante,
        int CodigoRestaurante,
        string NombreRestaurante,
        DateTime FechaOperacion,
        int TotalTransacciones,
        decimal VentaTotal,
        decimal TicketPromedio,
        decimal VentaNeta,
        int CantDepositos,
        decimal TotalDepositos,
        int CantidadCierres);
}
