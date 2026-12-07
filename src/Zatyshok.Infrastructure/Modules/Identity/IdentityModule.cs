using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>Services of the module «Ідентифікація та доступ» (table 9.6): password hashes, sign-in and the own account.</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        // Stateless, so one for the application.
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        return services;
    }
}
