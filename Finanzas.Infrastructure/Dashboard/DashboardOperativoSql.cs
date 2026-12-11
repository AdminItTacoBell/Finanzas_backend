using System.Text.Json;
using Dapper;
using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Common;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Finanzas.Infrastructure.Dashboard;

internal sealed class DashboardOperativoSql(IFinanceDbConnectionFactory conexiones, ErpInternalApiClient erp,
    ILogger<DashboardOperativoSql> logger) : IDashboardOperativo
{
    public async Task<DashboardOperativoFiltros> FiltrosAsync(int usuario, int pais, CancellationToken ct)
    {
        var alcance = await ObtenerAlcanceAsync(usuario, pais, ct);
        return new(alcance.Moneda, alcance.Ubicaciones);
    }

    public async Task<DashboardOperativoResponse> ConsultarAsync(int usuario, DashboardOperativoConsulta consulta, CancellationToken ct)
    {
        var desde = consulta.Desde.Date;
        var hasta = consulta.Hasta.Date;
        if (desde.Year < 2000 || hasta.Year > 9998 || desde > hasta || (hasta - desde).TotalDays >= 366)
            throw new ArgumentException("Selecciona un período válido de hasta 366 días.");
        var alcance = await ObtenerAlcanceAsync(usuario, consulta.IdPais, ct);
        var permitidas = alcance.Ubicaciones.Select(x => x.Id).ToHashSet();
        var seleccion = consulta.TodasUbicaciones ? permitidas.ToArray() : (consulta.IdsUbicacion ?? []).Distinct().ToArray();
        if (!permitidas.IsSupersetOf(seleccion))
            throw new UnauthorizedAccessException("La selección contiene ubicaciones fuera de tu alcance.");
        var tiendas = seleccion.SelectMany(id => alcance.RestaurantesPorUbicacion.GetValueOrDefault(id) ?? [])
            .Intersect(alcance.Permitidos).ToArray();
        var parametros = new
        {
            Ubicaciones = JsonSerializer.Serialize(seleccion),
            Caja = JsonSerializer.Serialize(seleccion.Intersect(alcance.Caja)),
            Bodega = JsonSerializer.Serialize(seleccion.Intersect(alcance.Bodega)),
            Restaurantes = JsonSerializer.Serialize(tiendas),
            Permitidos = JsonSerializer.Serialize(alcance.Permitidos),
            CatalogoUbicaciones = alcance.CatalogoJson,
            consulta.IdPais,
            Desde = desde,
            Fin = hasta.AddDays(1)
        };
        await using var conexion = conexiones.CreateConnection();
        await conexion.OpenAsync(ct);
        async Task<IReadOnlyList<T>> LeerAsync<T>(string sql) =>
            (await conexion.QueryAsync<T>(new CommandDefinition(sql, parametros, cancellationToken: ct))).AsList();

        var validacion = await LeerAsync<DashboardGrupo>(DashboardOperativoConsultas.Validacion);
        var fondos = await LeerAsync<DashboardGrupo>(DashboardOperativoConsultas.Fondos);
        var reposicion = (await LeerAsync<DashboardIndicador>(DashboardOperativoConsultas.Reposicion)).Single();
        var gastos = await LeerAsync<DashboardGasto>(DashboardOperativoConsultas.Gastos);
        var pendientes = await LeerAsync<DashboardPendiente>(DashboardOperativoConsultas.Pendientes);
        var avisos = new List<string>
        {
            "Pendientes y fondos son actuales; el período aplica a gastos y conciliación.",
            "Gastos aprobados por fecha del gasto: el flujo actual no almacena una fecha de contabilización independiente.",
            "Conciliación muestra resultados publicados de tiendas autorizadas. Los movimientos sin tienda no se incluyen. El importe por revisar no equivale a dinero faltante."
        };
        var disponible = tiendas.Length > 0;
        IReadOnlyList<DashboardConciliacion> conciliacion = [];
        if (disponible)
        {
            try { conciliacion = await LeerAsync<DashboardConciliacion>(DashboardOperativoConsultas.Conciliacion); }
            catch (SqlException ex) when (ex.Number == 208)
            {
                logger.LogWarning(ex, "Fuente de conciliación no disponible para Dashboard Finanzas");
                disponible = false;
                avisos.Add("Conciliación no está disponible en este entorno; no se representa como cero.");
            }
        }
        else
        {
            avisos.Add("No hay restaurantes de conciliación autorizados en la selección actual.");
        }
        return new(DateTime.UtcNow, alcance.Moneda, validacion, reposicion, fondos, gastos, conciliacion, disponible, pendientes, avisos);
    }

    private async Task<AlcanceDashboard> ObtenerAlcanceAsync(int usuario, int pais, CancellationToken ct)
    {
        if (pais <= 0)
            throw new ArgumentException("Selecciona un país.");
        await using var conexion = conexiones.CreateConnection();
        var ubicaciones = (await conexion.QueryAsync<int>(new CommandDefinition("""
            SELECT DISTINCT idUbicacion FROM finanzas.Cheque WHERE idUsuarioAsignado=@Usuario AND idUbicacion IS NOT NULL;
            """, new { Usuario = usuario }, cancellationToken: ct))).ToArray();
        var respuesta = await erp.PostAsync<AutorizacionDashboard>("api/internal/finanzas/dashboard-operativo/alcance",
            new { IdUsuario = usuario, IdPais = pais, UbicacionesConCheque = ubicaciones }, ct)
            ?? throw new ExternalServiceUnavailableException("Administración no devolvió el alcance para consultar Dashboard Finanzas.");
        return respuesta.Alcance ?? throw new UnauthorizedAccessException(respuesta.Restriccion ?? "No tienes permiso para consultar Dashboard Finanzas.");
    }

    private sealed record AlcanceDashboard(string Moneda, IReadOnlyList<DashboardUbicacion> Ubicaciones, int[] Permitidos,
        int[] Caja, int[] Bodega, Dictionary<int, int[]> RestaurantesPorUbicacion, string CatalogoJson);
    private sealed record AutorizacionDashboard(AlcanceDashboard? Alcance, string? Restriccion);
}
