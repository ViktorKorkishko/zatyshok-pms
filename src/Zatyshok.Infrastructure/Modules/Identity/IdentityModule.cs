using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>Services of the module «Ідентифікація та доступ» (table 9.6): password hashes, sign-in, the own account and the staff accounts.</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        // Stateless, so one for the application.
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        services.AddScoped<StaffAccountService>();
        return services;
    }
}
