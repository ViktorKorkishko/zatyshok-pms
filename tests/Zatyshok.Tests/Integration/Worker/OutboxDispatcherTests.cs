using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// Sending the outbox (FR-39, UC-22): due letters only, a failed attempt repeated later with a doubling delay, a
/// letter not delivered after the last attempt (A1), no body kept for a letter with a secret (12.8.5), and two
/// Workers at once sending each letter once (FOR UPDATE SKIP LOCKED, 10.4).
/// </summary>
[Trait("Category", "Integration")]
public class OutboxDispatcherTests(WorkerFixture worker) : IClassFixture<WorkerFixture>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        worker.Sender.Reset();
        await using var db = worker.CreateDbContext();
        await db.OutboxMessages.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task DueLetterIsSentAndALaterOneWaits()
    {
        var due = await QueueAsync(LetterTypes.BookingConfirmed, "olena@example.com");
        var later = await QueueAsync(LetterTypes.BookingConfirmed, "later@example.com", queuedAtUtc: DateTime.UtcNow.AddHours(1));

        var handled = await SendAsync();
        var sent = await FindAsync(due.Id);

        Assert.Equal(1, handled);
        var letter = Assert.Single(worker.Sender.Attempts);
        Assert.Equal((due.Id, "olena@example.com", "Бронювання підтверджено", "Текст листа."), (letter.Id, letter.Recipient, letter.Subject, letter.Body));
        Assert.Equal((OutboxMessageStatus.Sent, 1, "Текст листа."), (sent.Status, sent.AttemptCount, sent.Body));
        Assert.NotNull(sent.SentAtUtc);
        Assert.Equal(OutboxMessageStatus.Pending, (await FindAsync(later.Id)).Status);
    }

    [Fact]
    public async Task FailedAttemptIsRepeatedAfterTheDelay()
    {
        worker.Sender.FailFor["down@example.com"] = true;
        var message = await QueueAsync(LetterTypes.BookingChanged, "down@example.com");

        var before = DateTime.UtcNow;
        await SendAsync();
        await SendAsync();
        var failed = await FindAsync(message.Id);

        // The second pass does not take the letter again: its next attempt is a minute later.
        Assert.Single(worker.Sender.Attempts);
        Assert.Equal((OutboxMessageStatus.Pending, 1, "IOException: Поштовий сервер недоступний."), (failed.Status, failed.AttemptCount, failed.LastError));
        Assert.InRange(failed.NextAttemptAtUtc, before.AddMinutes(1), DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task LetterIsNotDeliveredAfterTheLastAttempt()
    {
        // Without a delay every attempt is due at once, so one pass makes them all.
        await using var services = worker.BuildServices(new Dictionary<string, string?>
        {
            ["Worker:Outbox:MaxAttempts"] = "3",
            ["Worker:Outbox:RetryDelay"] = "00:00:00",
        });
        worker.Sender.FailFor["down@example.com"] = true;
        var message = await QueueAsync(LetterTypes.BookingCancelled, "down@example.com");

        await SendAsync(services);
        await SendAsync(services);
        var failed = await FindAsync(message.Id);

        Assert.Equal(3, worker.Sender.Attempts.Count);
        Assert.Equal((OutboxMessageStatus.Failed, 3), (failed.Status, failed.AttemptCount));
        Assert.Null(failed.SentAtUtc);
    }

    [Theory]
    [InlineData(LetterTypes.EmailConfirmation, false)]
    [InlineData(LetterTypes.PasswordReset, true)]
    [InlineData(LetterTypes.TemporaryPassword, false)]
    public async Task LetterWithASecretKeepsNoBody(string type, bool fails)
    {
        await using var services = worker.BuildServices(new Dictionary<string, string?> { ["Worker:Outbox:MaxAttempts"] = "1" });
        if (fails)
        {
            worker.Sender.FailFor["user@example.com"] = true;
        }

        var message = await QueueAsync(type, "user@example.com");
        await SendAsync(services);
        var done = await FindAsync(message.Id);

        Assert.Equal("Текст листа.", Assert.Single(worker.Sender.Attempts).Body);
        Assert.Equal(fails ? OutboxMessageStatus.Failed : OutboxMessageStatus.Sent, done.Status);
        Assert.Equal(OutboxDispatcher.RemovedBody, done.Body);
    }

    [Fact]
    public async Task PendingLetterWithASecretKeepsItsBodyForTheNextAttempt()
    {
        worker.Sender.FailFor["user@example.com"] = true;
        var message = await QueueAsync(LetterTypes.PasswordReset, "user@example.com");

        await SendAsync();

        Assert.Equal("Текст листа.", (await FindAsync(message.Id)).Body);
    }

    [Fact]
    public async Task TwoWorkersSendEachLetterOnce()
    {
        worker.Sender.Delay = TimeSpan.FromMilliseconds(200);
        var letters = new List<OutboxMessage>();
        for (var i = 0; i < 6; i++)
        {
            letters.Add(await QueueAsync(LetterTypes.BookingConfirmed, $"guest{i}@example.com"));
        }

        var handled = await Task.WhenAll(SendAsync(), SendAsync());

        Assert.Equal(6, handled.Sum());
        Assert.True(handled.All(h => h > 0), "both Workers took letters");
        Assert.Equal(letters.Select(l => l.Id).Order(), worker.Sender.Attempts.Select(a => a.Id).Order());
        await using var db = worker.CreateDbContext();
        Assert.Equal(6, await db.OutboxMessages.CountAsync(m => m.Status == OutboxMessageStatus.Sent && m.AttemptCount == 1));
    }

    private Task<int> SendAsync(ServiceProvider? services = null)
        => worker.RunAsync(s => s.GetRequiredService<OutboxDispatcher>().SendDueAsync(CancellationToken.None), services);

    private async Task<OutboxMessage> QueueAsync(string type, string recipient, DateTime? queuedAtUtc = null)
    {
        await using var db = worker.CreateDbContext();
        var message = new OutboxMessage(type, recipient, "Бронювання підтверджено", "Текст листа.", queuedAtUtc ?? DateTime.UtcNow.AddSeconds(-1));
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync();
        return message;
    }

    private async Task<OutboxMessage> FindAsync(Guid id)
    {
        await using var db = worker.CreateDbContext();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id);
    }
}
