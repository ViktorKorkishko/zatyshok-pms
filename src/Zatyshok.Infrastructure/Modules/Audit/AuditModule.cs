using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>
/// Services of the module «Аудит» (table 9.6): the log for the other modules and its view. The entries of the
/// audited entities are written by <see cref="AuditLogWriter"/>, which every context of the application has.
/// </summary>
public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddScoped<IAuditTrail, AuditTrail>();
        services.AddScoped<AuditLogService>();

        // NFR-10: the Worker deletes the entries older than 3 years.
        services.AddScheduledJob<AuditRetentionJob>(AuditRetentionJob.Name);
        return services;
    }
}
