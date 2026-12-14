using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Auditoria;
using Finanzas.Application.Catalogos;
using Finanzas.Application.Conciliacion;
using Finanzas.Application.IntegracionContable;
using Finanzas.Application.Liquidaciones;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Finanzas.Infrastructure.Catalogos;
using Finanzas.Infrastructure.Dashboard;
using Finanzas.Infrastructure.Conciliacion;
using Finanzas.Infrastructure.Liquidaciones;
using Finanzas.Infrastructure.Persistence;
using Finanzas.Infrastructure.Reportes;
using Finanzas.Infrastructure.Auditoria;
using Finanzas.Infrastructure.IntegracionContable;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Finanzas.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFinanceInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IFinanceDbConnectionFactory, SqlFinanceDbConnectionFactory>();
        services.AddScoped<ErpInternalApiClient>();
        services.AddScoped<ICatalogoProductos, CatalogoProductosSql>();
        services.AddScoped<IAuditoriaFinancieraService, AuditoriaConsultasSql>();
        services.AddDbContext<IntegracionContableDbContext>((provider, options) => options.UseSqlServer(
            provider.GetRequiredService<IConfiguration>().GetConnectionString("FinanceDb")));
        services.AddScoped<AuditoriaIntegracionContable>();
        services.AddScoped<IIntegracionContableService, IntegracionContableService>();
        services.AddHttpClient<IntegracionGpApiClient>((provider, client) =>
        {
            var url = provider.GetRequiredService<IConfiguration>()["IntegracionGpApi:BaseUrl"];
            if (Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var destino) && destino.Scheme is "https" or "http")
                client.BaseAddress = destino;
            client.Timeout = TimeSpan.FromSeconds(90);
        });
        services.AddScoped<ReportesVentasSql>();
        services.AddScoped<IReportesVentas>(provider => provider.GetRequiredService<ReportesVentasSql>());
        services.AddScoped<ISincronizacionInventario>(provider => provider.GetRequiredService<ReportesVentasSql>());
        services.AddScoped<IConciliacionInventarioDetalle>(provider => provider.GetRequiredService<ReportesVentasSql>());
        services.AddScoped<IResumenVentasInventario>(provider => provider.GetRequiredService<ReportesVentasSql>());
        services.AddScoped<IReportesSobres, ReportesSobresSql>();
        services.AddScoped<IFacturasPos, FacturasPosSql>();
        services.AddScoped<IDashboardVentas, DashboardVentasSql>();
        services.AddScoped<IDashboardOperativo, DashboardOperativoSql>();
        services.AddScoped<ILibrosFiscales, LibrosFiscalesSql>();
        services.AddScoped<INotasCredito, NotasCreditoSql>();
        services.AddScoped<ICatalogosLiquidaciones, CatalogosLiquidacionesSql>();
        services.AddScoped<ICuentasContables, CuentasContablesSql>();
        services.AddScoped<IFacturaSatDetalle, FacturaSatDetalleSql>();
        services.AddScoped<IFacturaSatBusqueda, FacturaSatBusquedaSql>();
        services.AddScoped<ICapturaViaticosOficina, CapturaViaticosOficinaSql>();
        services.AddScoped<ICapturaViaticosBodega, ChequesSql>();
        services.AddScoped<IRevisionViaticosBodega, ChequesSql>();
        services.AddScoped<ICapturaCajaChica, ChequesSql>();
        services.AddScoped<IRevisionCajaChica, ChequesSql>();
        services.AddScoped<IRevisionViaticosOficina, CapturaViaticosOficinaSql>();
        services.AddScoped<ICentroLiquidaciones, CentroLiquidacionesSql>();
        services.AddScoped<IMisLiquidaciones, MisLiquidacionesSql>();
        services.AddScoped<IListadosLiquidaciones, ListadosLiquidacionesSql>();
        services.AddScoped<IIndicadoresFinanzas, IndicadoresFinanzasSql>();
        services.AddScoped<ISalidasLote, ListadosLiquidacionesSql>();
        services.AddScoped<IExportacionesChequeBodega, ListadosLiquidacionesSql>();
        services.AddScoped<ICuentasBancarias, CuentasBancariasSql>();
        services.AddScoped<IReintegrosOficina, ReintegrosOficinaSql>();
        services.AddScoped<IConsultasCheques, ChequesSql>();
        services.AddScoped<IParcialesBodega, ChequesSql>();
        services.AddScoped<IEscriturasCheques, ChequesSql>();
        services.AddScoped<ComprobantesChequeS3>();
        services.AddScoped<ConciliacionConsultasSql>();
        services.AddSingleton<OriginalesConciliacionS3>();
        services.AddScoped<IConciliacionConsultas>(provider => provider.GetRequiredService<ConciliacionConsultasSql>());
        services.AddScoped<IConciliacionGestion>(provider => provider.GetRequiredService<ConciliacionConsultasSql>());
        services.AddScoped<IConciliacionRecepcion>(provider => provider.GetRequiredService<ConciliacionConsultasSql>());
        services.AddScoped<IConciliacionProcesamiento>(provider => provider.GetRequiredService<ConciliacionConsultasSql>());
        return services;
    }
}

