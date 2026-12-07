using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>Filters of the audit log (FR-04, UC-19); null means "any". The period is [from, to) in UTC.</summary>
public sealed record AuditLogFilter(
    DateTime? FromUtc,
    DateTime? ToUtc,
    Guid? UserId,
    string? EntityType,
    Guid? EntityId,
    AuditAction? Action,
    Guid? HotelId);

/// <summary>
/// The view of the audit log (FR-04, UC-19): the administrator sees the whole network, a hotel manager only the
/// entries of the own hotel (the hotel scope, 9.6). The log is read only: entries are never changed (NFR-10).
/// </summary>
public class AuditLogService(ZatyshokDbContext db, IHotelScope scope)
{
    public Task<PagedList<AuditLog>> ListAsync(AuditLogFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (scope.HotelId is { } ownHotel)
        {
            query = query.Where(a => a.HotelId == ownHotel);
        }

        if (filter.HotelId is { } hotelId)
        {
            scope.EnsureIncludes(hotelId);
            query = query.Where(a => a.HotelId == hotelId);
        }

        if (filter.FromUtc is { } from)
        {
            query = query.Where(a => a.OccurredAtUtc >= from);
        }

        if (filter.ToUtc is { } to)
        {
            query = query.Where(a => a.OccurredAtUtc < to);
        }

        if (filter.UserId is { } userId)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityType))
        {
            var entityType = filter.EntityType.Trim();
            query = query.Where(a => a.EntityType == entityType);
        }

        if (filter.EntityId is { } entityId)
        {
            query = query.Where(a => a.EntityId == entityId);
        }

        if (filter.Action is { } action)
        {
            query = query.Where(a => a.Action == action);
        }

        // The newest first; the id keeps the order of entries of one moment stable between pages.
        return query.OrderByDescending(a => a.OccurredAtUtc).ThenBy(a => a.Id).ToPagedListAsync(page, cancellationToken);
    }
}
