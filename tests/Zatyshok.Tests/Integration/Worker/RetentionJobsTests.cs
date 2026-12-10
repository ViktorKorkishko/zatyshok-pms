using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Audit;
using Zatyshok.Infrastructure.Modules.Notifications;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// The retention periods of table 12.13: letters 90 days after they were queued, unless still waiting; audit entries
/// after 3 years (NFR-10), which the trigger of the log allows only then. All jobs of the modules are registered.
/// </summary>
[Trait("Category", "Integration")]
public class RetentionJobsTests(WorkerFixture worker) : IClassFixture<WorkerFixture>
{
    [Fact]
    public void WorkerHasTheJobsOfTheModules()
        => Assert.Equal(
            ["audit-retention", "unconfirmed-accounts", "expired-tokens", "no-shows", "outbox-retention"],
            worker.Services.GetRequiredService<ScheduledJobRunner>().Jobs.Select(j => j.Name));

    [Fact]
    public async Task LettersAreDeletedAfter90DaysUnlessStillWaiting()
    {
        var old = DateTime.UtcNow.AddDays(-91);
        var oldSent = await QueueAsync(old, l => l.MarkSent(old.AddMinutes(1)));
        var oldFailed = await QueueAsync(old, l => l.MarkAttemptFailed("550", old.AddMinutes(1), maxAttempts: 1));
        var oldWaiting = await QueueAsync(old, _ => { });
        var recentSent = await QueueAsync(DateTime.UtcNow.AddDays(-89), l => l.MarkSent(DateTime.UtcNow.AddDays(-89)));

        await worker.RunAsync(s => s.GetRequiredService<OutboxRetentionJob>().RunAsync(CancellationToken.None));

        await using var db = worker.CreateDbContext();
        var left = await db.OutboxMessages.Select(m => m.Id).ToListAsync();
        Assert.DoesNotContain(oldSent, left);
        Assert.DoesNotContain(oldFailed, left);
        Assert.Contains(oldWaiting, left);
        Assert.Contains(recentSent, left);
    }

    [Fact]
    public async Task AuditEntriesAreDeletedAfterThreeYears()
    {
        var expired = await AddAuditEntryAsync(DateTime.UtcNow.AddYears(-3).AddDays(-2));
        var kept = await AddAuditEntryAsync(DateTime.UtcNow.AddYears(-3).AddDays(2));

        var deleted = await worker.RunAsync(s => s.GetRequiredService<AuditRetentionJob>().RunAsync(CancellationToken.None));

        await using var db = worker.CreateDbContext();
        Assert.True(deleted >= 1);
        Assert.False(await db.AuditLogs.AnyAsync(a => a.Id == expired));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Id == kept));
    }

    private async Task<Guid> QueueAsync(DateTime queuedAtUtc, Action<OutboxMessage> then)
    {
        await using var db = worker.CreateDbContext();
        var letter = new OutboxMessage(LetterTypes.BookingConfirmed, $"guest.{TestData.Unique()}@example.com", "Тема", "Текст.", queuedAtUtc);
        then(letter);
        db.OutboxMessages.Add(letter);
        await db.SaveChangesAsync();
        return letter.Id;
    }

    private async Task<Guid> AddAuditEntryAsync(DateTime occurredAtUtc)
    {
        await using var db = worker.CreateDbContext();
        var entry = new AuditLog { OccurredAtUtc = occurredAtUtc, Action = AuditAction.Update, EntityType = "Room", EntityId = Guid.NewGuid() };
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }
}
