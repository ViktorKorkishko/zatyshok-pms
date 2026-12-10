using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Zatyshok.Domain.Common;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Modules.Audit;
using Zatyshok.Infrastructure.Modules.Billing;
using Zatyshok.Infrastructure.Modules.Bookings;
using Zatyshok.Infrastructure.Modules.FrontDesk;
using Zatyshok.Infrastructure.Modules.Guests;
using Zatyshok.Infrastructure.Modules.Housekeeping;
using Zatyshok.Infrastructure.Modules.Identity;
using Zatyshok.Infrastructure.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Reporting;
using Zatyshok.Infrastructure.Modules.Rooms;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddZatyshokInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = BuildConnectionString(configuration);
        services.AddDbContext<ZatyshokDbContext>((scope, options) => options
            .UseZatyshokNpgsql(connectionString)
            .AddSaveInterceptors(scope));

        // The clock of the services (shared core, figure 9.7): the current date of a hotel is read from it.
        // The API tests replace it to fix "today".
        services.AddSingleton(TimeProvider.System);

        // Outside a request (the Worker) nobody is signed in and the whole network is in scope; the API registers the
        // user and the hotel scope of the request instead. Without them the host of the Worker, which checks every
        // registration in Development, does not start.
        services.TryAddScoped<ICurrentUser>(_ => SystemUser.Instance);
        services.TryAddScoped<IHotelScope>(_ => NetworkScope.Instance);

        // The hotels of the records of a request, for the audit entries of records that do not keep their hotel.
        services.AddScoped<KnownHotels>();

        // The scheduled jobs of the Worker; each module registers its own (AddScheduledJob).
        services.AddOptions<ScheduledJobSettings>().BindConfiguration(ScheduledJobSettings.Section);
        services.AddSingleton<ScheduledJobRunner>();

        // Application services of the modules (9.4.1); each module registers its own.
        services.AddAuditModule();
        services.AddIdentityModule();
        services.AddRoomsModule();
        services.AddGuestsModule();
        services.AddBookingsModule();
        services.AddNotificationsModule();
        services.AddHousekeepingModule();
        services.AddBillingModule();
        services.AddFrontDeskModule();
        services.AddReportingModule();
        return services;
    }

    /// <summary>
    /// Npgsql options of the application's context. Public so that the API integration tests can
    /// point the same context at their temporary database.
    /// </summary>
    public static DbContextOptionsBuilder UseZatyshokNpgsql(this DbContextOptionsBuilder options, string connectionString)
        // An invoice is always read with two collections, Items and Payments (AutoInclude in
        // InvoiceConfiguration). EF then warns on every such query until the query splitting is set
        // explicitly. SingleQuery is EF's default anyway: one round trip and one consistent snapshot,
        // and an invoice has only tens of lines, so the joined result stays small.
        => options.UseNpgsql(
            connectionString,
            npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery));

    /// <summary>
    /// Adds what every save of the application does besides the changes themselves: first the dispatcher of domain
    /// events (9.4.2), then the audit log of the audited entities (FR-04), which so sees the changes of the event
    /// handlers too. <paramref name="scope"/> is the service provider of the scope that owns the context (the first
    /// argument of the <c>AddDbContext</c> options action): the handlers and the user come from it. Public so that
    /// the API integration tests can register the same context; a context without it would save bookings without
    /// their letters and audit entries.
    /// </summary>
    public static DbContextOptionsBuilder AddSaveInterceptors(this DbContextOptionsBuilder options, IServiceProvider scope)
        => options.AddInterceptors(new DomainEventDispatcher(scope), new AuditLogWriter(scope));

    private static string BuildConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "Connection string 'Default' is not configured (appsettings.json).");

        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        // The password is intentionally absent from appsettings.json; it comes from
        // user-secrets or the DB_PASSWORD environment variable (see README).
        var password = configuration["DB_PASSWORD"];
        if (!string.IsNullOrEmpty(password))
        {
            builder.Password = password;
        }

        return builder.ConnectionString;
    }
}
