using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;
using MimeKit;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;

namespace Zatyshok.Tests.Modules.Notifications;

/// <summary>
/// The SMTP sender against a minimal SMTP server on the loopback interface (as smtp4dev in development): the letter
/// arrives as plain UTF-8 text with the sender of the settings, and a server that rejects it makes the send fail,
/// so the outbox counts a failed attempt.
/// </summary>
public class SmtpLetterSenderTests
{
    [Fact]
    public async Task LetterArrivesAsPlainUtf8TextFromTheConfiguredSender()
    {
        using var server = new TestSmtpServer(rejectRecipient: false);
        var sender = Create(server.Port);
        var id = Guid.NewGuid();

        await sender.SendAsync(new OutgoingLetter(id, "olena@example.com", "Бронювання №100001 підтверджено", "Чекаємо на вас 10 березня.\nЗатишок Львів"), CancellationToken.None);
        var message = MimeMessage.Load(new MemoryStream(Encoding.ASCII.GetBytes(await server.ReceivedAsync())));

        Assert.Equal("Бронювання №100001 підтверджено", message.Subject);
        Assert.Equal("olena@example.com", Assert.Single(message.To.Mailboxes).Address);
        var from = Assert.Single(message.From.Mailboxes);
        Assert.Equal(("Мережа готелів «Затишок»", "no-reply@zatyshok.ua"), (from.Name, from.Address));
        Assert.Equal($"{id:N}@zatyshok.ua", message.MessageId);
        Assert.NotNull(message.TextBody);
        Assert.Equal("Чекаємо на вас 10 березня.\nЗатишок Львів", message.TextBody.Replace("\r\n", "\n").TrimEnd('\n'));
        Assert.Equal(["MAIL FROM:<no-reply@zatyshok.ua>", "RCPT TO:<olena@example.com>"], server.Envelope);
    }

    [Fact]
    public async Task RejectedRecipientFailsTheSend()
    {
        using var server = new TestSmtpServer(rejectRecipient: true);
        var sender = Create(server.Port);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            sender.SendAsync(new OutgoingLetter(Guid.NewGuid(), "nobody@example.com", "Тема", "Текст"), CancellationToken.None));
    }

    private static SmtpLetterSender Create(int port)
        => new(Options.Create(new SmtpSettings { Host = "127.0.0.1", Port = port, Timeout = TimeSpan.FromSeconds(10) }));

    /// <summary>Answers one SMTP session: EHLO, MAIL, RCPT, DATA, QUIT; keeps the envelope and the message.</summary>
    private sealed class TestSmtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task<string> _session;

        public TestSmtpServer(bool rejectRecipient)
        {
            _listener.Start();
            _session = Task.Run(() => ServeAsync(rejectRecipient));
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public List<string> Envelope { get; } = [];

        public async Task<string> ReceivedAsync() => await _session.WaitAsync(TimeSpan.FromSeconds(10));

        public void Dispose() => _listener.Stop();

        private async Task<string> ServeAsync(bool rejectRecipient)
        {
            using var client = await _listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

            await writer.WriteLineAsync("220 localhost test SMTP");
            var data = new StringBuilder();
            while (await reader.ReadLineAsync() is { } line)
            {
                var command = line.ToUpperInvariant();
                if (command.StartsWith("EHLO") || command.StartsWith("HELO"))
                {
                    await writer.WriteLineAsync("250 localhost");
                }
                else if (command.StartsWith("MAIL FROM"))
                {
                    Envelope.Add(line);
                    await writer.WriteLineAsync("250 OK");
                }
                else if (command.StartsWith("RCPT TO"))
                {
                    Envelope.Add(line);
                    await writer.WriteLineAsync(rejectRecipient ? "550 No such user" : "250 OK");
                }
                else if (command == "DATA")
                {
                    await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                    while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                    {
                        data.Append(dataLine.StartsWith("..") ? dataLine[1..] : dataLine).Append("\r\n");
                    }

                    await writer.WriteLineAsync("250 Queued");
                }
                else if (command == "QUIT")
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
                else
                {
                    // RSET after a rejected recipient, NOOP and the like.
                    await writer.WriteLineAsync("250 OK");
                }
            }

            return data.ToString();
        }
    }
}
