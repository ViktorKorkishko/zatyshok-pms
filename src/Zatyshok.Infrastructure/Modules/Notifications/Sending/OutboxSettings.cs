using Zatyshok.Domain.Modules.Notifications;

namespace Zatyshok.Infrastructure.Modules.Notifications.Sending;

/// <summary>The queue settings of the Worker (configuration section <c>Worker:Outbox</c>, 12.3.2, UC-22 A1).</summary>
public sealed class OutboxSettings
{
    public const string Section = "Worker:Outbox";

    /// <summary>How often the Worker looks for letters that are due.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Letters sent in one pass; a full pass is followed by the next one at once.</summary>
    public int BatchSize { get; init; } = 20;

    /// <summary>Attempts before a letter is marked as not delivered (UC-22 A1: up to 5).</summary>
    public int MaxAttempts { get; init; } = OutboxMessage.DefaultMaxAttempts;

    /// <summary>Delay after the first failed attempt; it doubles after each next one.</summary>
    public TimeSpan RetryDelay { get; init; } = OutboxMessage.DefaultRetryDelay;

    /// <summary>How long sent and failed letters are kept before the scheduled deletion (table 12.13: 90 days).</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(90);
}
