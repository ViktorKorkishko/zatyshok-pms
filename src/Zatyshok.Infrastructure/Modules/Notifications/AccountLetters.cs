using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Identity.Events;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Handlers of the account events of table 9.7: each queues a letter in the outbox in the transaction of the
/// account change, so a link never comes for a token that was not saved, and the Worker sends it later (UC-22).
/// The letters have no deduplication key: a user may ask for a link again, and each letter is a new one.
/// </summary>
internal sealed class AccountLetters(ZatyshokDbContext db, ClientLinks links)
    : IDomainEventHandler<GuestRegistered>, IDomainEventHandler<PasswordResetRequested>, IDomainEventHandler<TemporaryPasswordIssued>
{
    public Task HandleAsync(GuestRegistered domainEvent, CancellationToken cancellationToken)
    {
        var link = links.WithToken(isStaff: false, "confirm-email", domainEvent.ConfirmationToken);
        Queue(LetterTypes.EmailConfirmation, domainEvent.UserId, domainEvent.Email, AccountLetterText.EmailConfirmation(domainEvent, link), domainEvent.OccurredAtUtc);
        return Task.CompletedTask;
    }

    public Task HandleAsync(PasswordResetRequested domainEvent, CancellationToken cancellationToken)
    {
        var link = links.WithToken(domainEvent.IsStaff, "reset-password", domainEvent.Token);
        Queue(LetterTypes.PasswordReset, domainEvent.UserId, domainEvent.Email, AccountLetterText.PasswordReset(domainEvent, link), domainEvent.OccurredAtUtc);
        return Task.CompletedTask;
    }

    public Task HandleAsync(TemporaryPasswordIssued domainEvent, CancellationToken cancellationToken)
    {
        var letter = AccountLetterText.TemporaryPassword(domainEvent, links.Page(isStaff: true, "login"));
        Queue(LetterTypes.TemporaryPassword, domainEvent.UserId, domainEvent.Email, letter, domainEvent.OccurredAtUtc);
        return Task.CompletedTask;
    }

    private void Queue(string type, Guid userId, string email, Letter letter, DateTime nowUtc)
        => db.OutboxMessages.Add(new OutboxMessage(type, email, letter.Subject, letter.Body, nowUtc, LetterTypes.UserEntity, userId));
}
