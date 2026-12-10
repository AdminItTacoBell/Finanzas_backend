using Finanzas.Application.Abstractions.Data;
using Finanzas.Application.Reportes;
using Finanzas.Infrastructure.Integrations.Erp;
using Finanzas.Infrastructure.Persistence;
using Finanzas.Infrastructure.Reportes;
using Microsoft.Extensions.DependencyInjection;

namespace Finanzas.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFinanceInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IFinanceDbConnectionFactory, SqlFinanceDbConnectionFactory>();
        services.AddScoped<ErpInternalApiClient>();
        services.AddScoped<IReportesVentas, ReportesVentasSql>();
        services.AddScoped<IReportesSobres, ReportesSobresSql>();
        services.AddScoped<IFacturasPos, FacturasPosSql>();
        services.AddScoped<IDashboardVentas, DashboardVentasSql>();
        return services;
    }
}

