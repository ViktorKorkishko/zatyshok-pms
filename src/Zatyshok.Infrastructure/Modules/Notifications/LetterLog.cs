using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Modules.Notifications.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>The letters about a record (<see cref="ILetterLog"/>), found by the index on the related entity.</summary>
internal sealed class LetterLog(ZatyshokDbContext db) : ILetterLog
{
    public async Task<IReadOnlyList<LetterInfo>> GetBookingLettersAsync(Guid bookingId, CancellationToken cancellationToken)
        => (await db.OutboxMessages.AsNoTracking()
                .Where(m => m.RelatedEntityType == LetterTypes.BookingEntity && m.RelatedEntityId == bookingId)
                .OrderBy(m => m.CreatedAtUtc)
                .ToListAsync(cancellationToken))
            .Select(m => new LetterInfo(m.Id, m.Type, m.Status.ToString(), m.AttemptCount, m.CreatedAtUtc, m.SentAtUtc))
            .ToList();
}
