using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Guests.Contracts;

namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>Services of the module «Гості та корпоративні клієнти»: guest profiles for the API and the contract for other modules (table 9.6).</summary>
public static class GuestsModule
{
    public static IServiceCollection AddGuestsModule(this IServiceCollection services)
    {
        // Scoped: one ZatyshokDbContext per request, shared by the services of the request.
        services.AddScoped<GuestService>();
        services.AddScoped<IGuestDirectory, GuestDirectory>();
        return services;
    }
}
