using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>Services of the module «Ідентифікація та доступ» (table 9.6): password hashes and sign-in.</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        // Stateless, so one for the application.
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<AuthService>();
        return services;
    }
}
