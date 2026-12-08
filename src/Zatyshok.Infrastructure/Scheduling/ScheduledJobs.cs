using Microsoft.Extensions.DependencyInjection;

namespace Zatyshok.Infrastructure.Scheduling;

/// <summary>
/// A periodic job of the Worker (9.2, 9.4.3): the no-shows, the unconfirmed accounts and the deletion of
/// data whose retention period is over (table 12.13). A pass handles every record that is due; a job that changes
/// records one by one gives each its own transaction, so one failed record does not stop the others and the next
/// pass takes it again.
/// </summary>
public interface IScheduledJob
{
    /// <summary>One pass; returns the number of records it changed or deleted.</summary>
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>A job known to <see cref="ScheduledJobRunner"/>; its name is used in the logs and for its lock.</summary>
public sealed record ScheduledJobRegistration(string Name, Type JobType);

/// <summary>The settings of the periodic jobs (configuration section <c>Worker:Jobs</c>).</summary>
public sealed class ScheduledJobSettings
{
    public const string Section = "Worker:Jobs";

    /// <summary>
    /// Time between two passes of all jobs. A no-show is marked at most this long after the end of the check-in day,
    /// an unconfirmed account is deleted at most this long after its 24 hours (FR-15, UC-01 A2).
    /// </summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(15);
}

public static class ScheduledJobServices
{
    /// <summary>Registers a job of a module: scoped, like the services it uses.</summary>
    public static IServiceCollection AddScheduledJob<TJob>(this IServiceCollection services, string name)
        where TJob : class, IScheduledJob
    {
        services.AddScoped<TJob>();
        services.AddSingleton(new ScheduledJobRegistration(name, typeof(TJob)));
        return services;
    }
}
