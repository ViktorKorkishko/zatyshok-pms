using Microsoft.Extensions.Options;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;

namespace Zatyshok.Worker;

/// <summary>
/// Sends the outbox (UC-22) every <see cref="OutboxSettings.PollInterval"/>; a full batch is followed by the next one
/// at once. A pass that fails as a whole (e.g. the database is unreachable) is logged and tried again on the next tick.
/// </summary>
public sealed class OutboxWorker(IServiceScopeFactory scopes, IOptions<OutboxSettings> options, ILogger<OutboxWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval);
        do
        {
            try
            {
                int handled;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    handled = await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().SendDueAsync(stoppingToken);
                }
                while (handled == options.Value.BatchSize && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Sending the outbox failed; the next pass will try again.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
