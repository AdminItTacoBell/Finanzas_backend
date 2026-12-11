namespace Finanzas.Application.Reportes;

public sealed record DashboardOperativoConsulta(int IdPais, DateTime Desde, DateTime Hasta, int[]? IdsUbicacion = null, bool TodasUbicaciones = true);
public sealed record DashboardUbicacion(int Id, string Codigo, string Nombre);
public sealed record DashboardOperativoFiltros(string Moneda, IReadOnlyList<DashboardUbicacion> Ubicaciones);
public sealed record DashboardIndicador(int Cantidad, decimal Monto);
public sealed record DashboardGrupo(string Tipo, int Cantidad, decimal Monto);
public sealed record DashboardGasto(string Ubicacion, decimal Monto);
public sealed record DashboardConciliacion(string Proveedor, string Categoria, int Cantidad, decimal Monto);
public sealed record DashboardPendiente(string Tipo, string Ubicacion, string Referencia, decimal Monto, DateTime? Desde);
public sealed record DashboardOperativoResponse(DateTime ActualizadoUtc, string Moneda,
    IReadOnlyList<DashboardGrupo> Validacion, DashboardIndicador Reposicion,
    IReadOnlyList<DashboardGrupo> Fondos, IReadOnlyList<DashboardGasto> Gastos,
    IReadOnlyList<DashboardConciliacion> Conciliacion, bool ConciliacionDisponible,
    IReadOnlyList<DashboardPendiente> Pendientes, IReadOnlyList<string> Avisos);

public interface IDashboardOperativo
{
    Task<DashboardOperativoFiltros> FiltrosAsync(int usuario, int pais, CancellationToken ct);
    Task<DashboardOperativoResponse> ConsultarAsync(int usuario, DashboardOperativoConsulta consulta, CancellationToken ct);
}
