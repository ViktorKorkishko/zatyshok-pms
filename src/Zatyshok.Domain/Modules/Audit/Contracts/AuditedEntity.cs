namespace Zatyshok.Domain.Modules.Audit.Contracts;

/// <summary>
/// An entity whose creation, changes and deletion go to the audit log by themselves (FR-04): the module that owns
/// the entity describes it once, and the log writes an entry for it in every save of the unit of work, with the
/// changed fields as old and new values. So no service can forget the log, and the log does not know the types of
/// the other modules (9.4.1, rule 2).
/// </summary>
public sealed class AuditedEntity
{
    private AuditedEntity(
        Type type, Func<object, IServiceProvider, Guid?> hotelOf, IEnumerable<string> personalFields, IEnumerable<string> skippedFields)
    {
        Type = type;
        HotelOf = hotelOf;
        PersonalFields = personalFields.ToHashSet(StringComparer.Ordinal);
        SkippedFields = skippedFields.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The class of the entity; its name is the entity type of the entries (Booking, Room, User).</summary>
    public Type Type { get; }

    /// <summary>
    /// The hotel of the entity: a hotel manager sees the entries of the own hotel (UC-19). It gets the services of the
    /// save's scope for an entity that knows its hotel only through another module, e.g. an invoice through its booking.
    /// </summary>
    public Func<object, IServiceProvider, Guid?> HotelOf { get; }

    /// <summary>Personal data (NFR-09): the entry names the field, but its values are written as «***».</summary>
    public IReadOnlySet<string> PersonalFields { get; }

    /// <summary>Fields never written: the password hash, and counters that other entries describe (logins).</summary>
    public IReadOnlySet<string> SkippedFields { get; }

    public static AuditedEntity Of<TEntity>(
        Func<TEntity, Guid?> hotelOf,
        IEnumerable<string>? personalFields = null,
        IEnumerable<string>? skippedFields = null)
        where TEntity : class
        => new(typeof(TEntity), (entity, _) => hotelOf((TEntity)entity), personalFields ?? [], skippedFields ?? []);

    /// <summary>
    /// An entity whose hotel is known to the services of the request rather than to the entity: an invoice, a payment
    /// or a cleaning task, whose hotel is that of its booking or room in another module (9.4.1, rule 1).
    /// </summary>
    public static AuditedEntity Of<TEntity>(
        Func<TEntity, IServiceProvider, Guid?> hotelOf,
        IEnumerable<string>? personalFields = null,
        IEnumerable<string>? skippedFields = null)
        where TEntity : class
        => new(typeof(TEntity), (entity, services) => hotelOf((TEntity)entity, services), personalFields ?? [], skippedFields ?? []);
}
