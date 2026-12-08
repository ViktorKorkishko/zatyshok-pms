using Microsoft.Extensions.Options;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Worker;

/// <summary>
/// Runs the scheduled jobs of the modules (<see cref="ScheduledJobRunner"/>) at start and then every
/// <see cref="ScheduledJobSettings.Interval"/>. A job that fails is logged by the runner and does not stop the others.
/// </summary>
public sealed class ScheduledJobsWorker(ScheduledJobRunner runner, IOptions<ScheduledJobSettings> options, ILogger<ScheduledJobsWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Scheduled jobs every {Interval}: {Jobs}.", options.Value.Interval, string.Join(", ", runner.Jobs.Select(j => j.Name)));

        using var timer = new PeriodicTimer(options.Value.Interval);
        do
        {
            try
            {
                await runner.RunAllAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is unreachable: no lock could be taken.
                logger.LogError(exception, "The scheduled jobs failed; the next pass will run them again.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
