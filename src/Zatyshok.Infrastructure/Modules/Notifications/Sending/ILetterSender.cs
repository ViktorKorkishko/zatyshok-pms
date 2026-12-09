namespace Zatyshok.Infrastructure.Modules.Notifications.Sending;

/// <summary>A letter as the mail server gets it.</summary>
public sealed record OutgoingLetter(Guid Id, string Recipient, string Subject, string Body);

/// <summary>
/// Hands a letter to the mail server (UC-22, step 3). Throws when the server does not accept it; the outbox then
/// counts a failed attempt. Tests replace it with a fake.
/// </summary>
public interface ILetterSender
{
    Task SendAsync(OutgoingLetter letter, CancellationToken cancellationToken);
}
