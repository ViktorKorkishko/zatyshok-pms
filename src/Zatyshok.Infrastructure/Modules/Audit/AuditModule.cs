using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Audit.Contracts;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>Services of the module «Аудит» (table 9.6): the log for the other modules.</summary>
public static class AuditModule
{
    public static IServiceCollection AddAuditModule(this IServiceCollection services)
    {
        services.AddScoped<IAuditTrail, AuditTrail>();
        return services;
    }
}
