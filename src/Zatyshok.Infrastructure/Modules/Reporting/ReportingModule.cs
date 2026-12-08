using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Modules.Reporting;

/// <summary>
/// Services of the module «Звітність» (table 9.6): the occupancy and revenue reports. It has no tables and no domain
/// model of its own: it reads the views of the "reporting" schema.
/// </summary>
public static class ReportingModule
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services)
    {
        services.AddScoped<ReportService>();
        return services;
    }
}
