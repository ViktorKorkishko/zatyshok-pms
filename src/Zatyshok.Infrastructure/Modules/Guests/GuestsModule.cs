using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Identity.Events;

namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>Services of the module «Гості та корпоративні клієнти»: guest profiles for the API and the contract for other modules (table 9.6).</summary>
public static class GuestsModule
{
    public static IServiceCollection AddGuestsModule(this IServiceCollection services)
    {
        // Scoped: one ZatyshokDbContext per request, shared by the services of the request.
        services.AddScoped<GuestService>();
        services.AddScoped<IGuestDirectory, GuestDirectory>();

        // The profile of a guest registered on the portal (UC-01), in the transaction of the account; with an account
        // deleted unconfirmed (UC-01 A2) goes its profile, unless bookings refer to it.
        services.AddScoped<GuestAccounts>();
        services.AddScoped<IDomainEventHandler<GuestRegistered>>(s => s.GetRequiredService<GuestAccounts>());
        services.AddScoped<IDomainEventHandler<UnconfirmedAccountDeleted>>(s => s.GetRequiredService<GuestAccounts>());
        return services;
    }
}
