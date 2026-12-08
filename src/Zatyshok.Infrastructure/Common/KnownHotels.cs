namespace Zatyshok.Infrastructure.Common;

/// <summary>
/// Hotels of the records a request has worked with, by the id of the record: a booking, an invoice, a room. An
/// invoice or a cleaning task does not keep its hotel (3NF, 12.1.2): it is the hotel of its booking or room, which
/// another module owns. The service that checks the hotel scope learns the hotel anyway and remembers it here, so
/// that the audit log can file the entry under that hotel (FR-04, UC-19) without reading another module's tables.
/// One instance per request (scoped).
/// </summary>
public sealed class KnownHotels
{
    private readonly Dictionary<Guid, Guid> _hotels = new();

    /// <summary>Remembers the hotel of the record <paramref name="recordId"/>.</summary>
    public void Remember(Guid recordId, Guid hotelId) => _hotels[recordId] = hotelId;

    /// <summary>The hotel of the record, or null when the request has not met it.</summary>
    public Guid? Find(Guid recordId) => _hotels.TryGetValue(recordId, out var hotelId) ? hotelId : null;
}
