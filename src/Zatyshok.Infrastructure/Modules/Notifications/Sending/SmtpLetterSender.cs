using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Zatyshok.Infrastructure.Modules.Notifications.Sending;

/// <summary>Sends a letter as plain UTF-8 text over SMTP with MailKit, one connection per letter.</summary>
internal sealed class SmtpLetterSender(IOptions<SmtpSettings> options) : ILetterSender
{
    public async Task SendAsync(OutgoingLetter letter, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var message = new MimeMessage
        {
            Subject = letter.Subject,
            Body = new TextPart("plain") { Text = letter.Body },
        };
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(letter.Recipient));

        // The id of the outbox row: a letter sent twice after a failure between sending and saving (10.4,
        // decision 2) can be recognised by it.
        message.MessageId = $"{letter.Id:N}@{settings.FromAddress.Split('@')[^1]}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.Timeout);

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, settings.Security, timeout.Token);
        if (!string.IsNullOrEmpty(settings.UserName))
        {
            await client.AuthenticateAsync(settings.UserName, settings.Password ?? string.Empty, timeout.Token);
        }

        await client.SendAsync(message, timeout.Token);
        await client.DisconnectAsync(quit: true, timeout.Token);
    }
}
