using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>Entries of other modules go to audit.AuditLogs through the DbContext of the request (FR-04).</summary>
internal sealed class AuditTrail(ZatyshokDbContext db, ICurrentUser currentUser) : IAuditTrail
{
    public void Add(AuditRecord record, DateTime occurredAtUtc)
        => db.AuditLogs.Add(new AuditLog
        {
            OccurredAtUtc = occurredAtUtc,
            UserId = record.UserId,
            UserName = record.UserName,
            HotelId = record.HotelId,
            Action = record.Action,
            EntityType = record.EntityType,
            EntityId = record.EntityId,
            Changes = record.Changes,
            CorrelationId = currentUser.CorrelationId,
        });
}
