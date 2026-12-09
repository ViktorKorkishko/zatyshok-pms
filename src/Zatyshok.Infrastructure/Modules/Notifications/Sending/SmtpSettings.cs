using MailKit.Security;

namespace Zatyshok.Infrastructure.Modules.Notifications.Sending;

/// <summary>
/// The mail server of the Worker (configuration section <c>Smtp</c>). In development it is smtp4dev from
/// docker-compose.yml (port 1025, no encryption); in production a transactional mail service on port 587 with
/// STARTTLS (figure 10.2), the port being a parameter (DigitalOcean blocks SMTP ports, table 10.1).
/// </summary>
public sealed class SmtpSettings
{
    public const string Section = "Smtp";

    public string Host { get; init; } = "localhost";

    public int Port { get; init; } = 1025;

    /// <summary>None (smtp4dev), StartTls (port 587) or SslOnConnect (port 465).</summary>
    public SecureSocketOptions Security { get; init; } = SecureSocketOptions.None;

    /// <summary>Login of the mail service; without it the Worker does not authenticate.</summary>
    public string? UserName { get; init; }

    /// <summary>From user-secrets or the environment variable <c>Smtp__Password</c>, never from appsettings.json.</summary>
    public string? Password { get; init; }

    public string FromAddress { get; init; } = "no-reply@zatyshok.ua";

    public string FromName { get; init; } = "Мережа готелів «Затишок»";

    /// <summary>Time for one letter: connecting, sending and disconnecting.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
}
