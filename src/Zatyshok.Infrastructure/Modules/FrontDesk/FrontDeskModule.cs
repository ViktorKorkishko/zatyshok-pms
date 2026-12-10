using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Modules.FrontDesk;

/// <summary>
/// Services of the module «Рецепція» (table 9.6): the orchestrator of the check-in, the check-out and the dashboard.
/// It has no tables and no domain model of its own.
/// </summary>
public static class FrontDeskModule
{
    public static IServiceCollection AddFrontDeskModule(this IServiceCollection services)
    {
        services.AddScoped<FrontDeskService>();
        return services;
    }
}
