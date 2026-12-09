using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Deletes the sent and the failed letters older than <see cref="OutboxSettings.Retention"/> (table 12.13: 90 days,
/// an assumption). A letter still waiting for an attempt stays whatever its age. The booking card then no longer
/// lists these letters.
/// </summary>
internal sealed class OutboxRetentionJob(ZatyshokDbContext db, TimeProvider time, IOptions<OutboxSettings> options) : IScheduledJob
{
    public const string Name = "outbox-retention";

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var before = time.GetUtcNow().UtcDateTime - options.Value.Retention;
        return db.OutboxMessages
            .Where(m => m.Status != OutboxMessageStatus.Pending && m.CreatedAtUtc < before)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
