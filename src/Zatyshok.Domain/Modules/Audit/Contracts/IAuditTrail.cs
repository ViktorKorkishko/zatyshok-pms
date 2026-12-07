namespace Zatyshok.Domain.Modules.Audit.Contracts;

/// <summary>An entry for the audit log from another module (FR-04), e.g. a login of the Identity module (UC-02 A1).</summary>
/// <param name="EntityType">Booking, Invoice, Payment, Room, User, ...</param>
/// <param name="UserId">Who did it; null for the system or an anonymous attempt.</param>
/// <param name="UserName">Staff member's name at the time of the action; null for guests.</param>
/// <param name="HotelId">Hotel the action concerns: a hotel manager sees only the entries of the own hotel (UC-19).</param>
/// <param name="Changes">Changed fields as JSON, with personal values masked (12.3.7).</param>
public sealed record AuditRecord(
    AuditAction Action,
    string EntityType,
    Guid? EntityId,
    Guid? UserId,
    string? UserName,
    Guid? HotelId,
    string? Changes = null);

/// <summary>
/// Public contract of the module «Аудит» (table 9.6): adds an entry to the append-only log in the unit of work of
/// the caller, so the entry is saved with the change it describes. The id of the request is added by the log.
/// </summary>
public interface IAuditTrail
{
    void Add(AuditRecord record, DateTime occurredAtUtc);
}
