using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Notifications.Sending;

/// <summary>
/// Sends the letters of the outbox (FR-39, UC-22): each due letter in a transaction of its own, which locks its row
/// with <c>FOR UPDATE SKIP LOCKED</c>, so a second Worker takes the next letter instead of the same one (10.4,
/// decision 2). This is the only place where a transaction waits for the network (9.4.1, rule 5): the row is
/// marked sent or failed in the same transaction. A failed attempt is repeated later with a doubling delay, and
/// after the last one the letter is not delivered (UC-22 A1); every failure is logged.
/// <para>
/// A letter with a one-time link or a temporary password keeps no body once it is sent or has failed (12.8.5): the
/// outbox is kept for 90 days, and the secret has no use after that anyway.
/// </para>
/// </summary>
public sealed class OutboxDispatcher(
    ZatyshokDbContext db,
    ILetterSender sender,
    IOptions<OutboxSettings> options,
    TimeProvider time,
    ILogger<OutboxDispatcher> logger)
{
    /// <summary>Text that replaces the body of a letter with a secret.</summary>
    public const string RemovedBody = "[Текст видалено після надсилання: лист містив одноразове посилання або тимчасовий пароль.]";

    private static readonly HashSet<string> LettersWithSecrets =
        [LetterTypes.EmailConfirmation, LetterTypes.PasswordReset, LetterTypes.TemporaryPassword];

    /// <summary>Sends up to <see cref="OutboxSettings.BatchSize"/> due letters; returns how many were handled.</summary>
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var handled = 0;
        while (handled < options.Value.BatchSize && await SendNextAsync(cancellationToken))
        {
            handled++;
        }

        return handled;
    }

    private async Task<bool> SendNextAsync(CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var now = Now();
        var id = (await db.Database
                .SqlQuery<Guid>($"""
                    SELECT "Id" FROM notifications."OutboxMessages"
                    WHERE "Status" = 'Pending' AND "NextAttemptAtUtc" <= {now}
                    ORDER BY "NextAttemptAtUtc"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken))
            .FirstOrDefault();
        if (id == Guid.Empty)
        {
            return false;
        }

        var message = await db.OutboxMessages.SingleAsync(m => m.Id == id, cancellationToken);
        var settings = options.Value;
        try
        {
            await sender.SendAsync(new OutgoingLetter(message.Id, message.Recipient, message.Subject, message.Body), cancellationToken);
            message.MarkSent(Now());
            logger.LogInformation("Letter {LetterId} ({Type}) sent, attempt {Attempt}.", message.Id, message.Type, message.AttemptCount);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            message.MarkAttemptFailed($"{exception.GetType().Name}: {exception.Message}", Now(), settings.MaxAttempts, settings.RetryDelay);
            if (message.Status == OutboxMessageStatus.Failed)
            {
                logger.LogError(exception, "Letter {LetterId} ({Type}) not delivered after {Attempts} attempts.", message.Id, message.Type, message.AttemptCount);
            }
            else
            {
                logger.LogWarning(
                    "Letter {LetterId} ({Type}) attempt {Attempt} failed: {Error}. Next attempt at {NextAttemptAtUtc:O}.",
                    message.Id, message.Type, message.AttemptCount, message.LastError, message.NextAttemptAtUtc);
            }
        }

        if (message.Status != OutboxMessageStatus.Pending && LettersWithSecrets.Contains(message.Type))
        {
            message.Body = RemovedBody;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
