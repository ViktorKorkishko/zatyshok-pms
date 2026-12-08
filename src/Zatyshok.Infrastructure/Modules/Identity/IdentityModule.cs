using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>Services of the module «Ідентифікація та доступ» (table 9.6): password hashes, sign-in, the own account and the staff accounts.</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        // Stateless, so one for the application.
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<AuthService>();
        services.AddScoped<ISessionCheck>(s => s.GetRequiredService<AuthService>());
        services.AddScoped<AccountService>();
        services.AddScoped<StaffAccountService>();

        // Contract of table 9.6: other modules see the staff only through it.
        services.AddScoped<IUserDirectory, UserDirectory>();

        // UC-01 A2: the Worker deletes the accounts not confirmed in 24 hours.
        services.AddScheduledJob<UnconfirmedAccountsJob>(UnconfirmedAccountsJob.Name);

        // Ended sessions and used links are deleted, so the tokens do not pile up.
        services.AddScheduledJob<ExpiredTokensJob>(ExpiredTokensJob.Name);

        // FR-04: accounts go to the audit log. The email of an account is personal data (NFR-09), the password hash
        // is never written, and the login counters are described by the Login, LoginFailed and Lockout entries.
        services.AddSingleton(AuditedEntity.Of<User>(
            u => u.HotelId,
            personalFields: [nameof(User.Email)],
            skippedFields: [nameof(User.PasswordHash), nameof(User.FailedLoginCount), nameof(User.LockoutEndUtc), nameof(User.LastLoginAtUtc)]));
        return services;
    }
}
