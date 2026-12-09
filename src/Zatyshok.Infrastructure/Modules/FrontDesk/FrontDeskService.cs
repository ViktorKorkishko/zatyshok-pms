using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Billing.Contracts;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.FrontDesk;

/// <summary>The invoice of a stay as the card shows it (UC-13, step 2).</summary>
/// <param name="Status">Open, PartiallyPaid or Paid.</param>
/// <param name="Balance">What the guest still owes; negative when a refund is due.</param>
public record StayInvoice(Guid Id, string Status, decimal Total, decimal Paid, decimal Balance, bool IsClosed);

/// <summary>A booking at the front desk: the stay with the guest, the room and the invoice (UC-12, step 6).</summary>
/// <param name="Status">New, Confirmed, CheckedIn, Completed, Cancelled or NoShow.</param>
/// <param name="GuestHasDocument">The profile has the document data required for check-in (FR-23).</param>
public record StayView(
    Guid BookingId,
    long BookingNumber,
    string Status,
    Guid HotelId,
    Guid GuestId,
    string GuestName,
    bool GuestHasDocument,
    Guid RoomCategoryId,
    string RoomCategoryName,
    Guid? RoomId,
    string? RoomNumber,
    DateOnly CheckInDate,
    DateOnly CheckOutDate,
    int GuestsCount,
    decimal TotalPrice,
    StayInvoice? Invoice)
{
    /// <summary>
    /// Only for an arrival of the dashboard (UC-21): a clean room waits for the guest — the one pre-assigned to the
    /// booking, or a free room of the booked category that no earlier arrival takes.
    /// </summary>
    public bool? HasReadyRoom { get; init; }
}

/// <summary>A room the guest of a booking may be checked in to (UC-12, step 2 and A1).</summary>
/// <param name="Status">Free, Reserved (for this booking) or Dirty (of the booked category, to clean first).</param>
/// <param name="IsBookedCategory">false — an upgrade to another category at the price of the booked one (UC-12 A1).</param>
public record RoomOption(
    Guid Id, string Number, int Floor, Guid RoomCategoryId, string RoomCategoryName, string Status, bool IsBookedCategory, bool IsReservedForThisBooking);

/// <summary>The front desk dashboard of a hotel on its current date (FR-22, UC-21).</summary>
/// <param name="Arrivals">Confirmed bookings arriving today or earlier, not checked in yet.</param>
/// <param name="Departures">Checked-in stays whose check-out date has come.</param>
/// <param name="InHouse">Every checked-in stay.</param>
/// <param name="RoomsByStatus">Active rooms by status: Free, Reserved, Occupied, Dirty, OutOfOrder.</param>
public record DashboardView(
    Guid HotelId,
    string HotelName,
    DateOnly Today,
    IReadOnlyList<StayView> Arrivals,
    IReadOnlyList<StayView> Departures,
    IReadOnlyList<StayView> InHouse,
    IReadOnlyDictionary<string, int> RoomsByStatus);

/// <summary>
/// The front desk (table 9.6, «Рецепція»): it owns no tables and orchestrates the modules through their contracts
/// (9.4.1, rule 2). A check-in changes the booking, the room and the invoice in one transaction (UC-12, step 5), and so
/// does a check-out, with the cleaning task that Housekeeping adds on the event BookingCompleted (UC-13, step 5). The
/// transaction is repeated after a transient failure; the hotel scope (FR-02) is that of the booking.
/// </summary>
public class FrontDeskService(
    ZatyshokDbContext db,
    IHotelScope scope,
    IBookingDirectory bookings,
    IStayDesk stays,
    IRoomInventory inventory,
    IRoomCatalog catalog,
    IGuestDirectory guests,
    IInvoiceLedger invoices,
    ICurrentUser currentUser,
    ILogger<FrontDeskService> logger)
{
    private static readonly string[] RoomStatuses = [RoomInfo.Free, RoomInfo.Reserved, RoomInfo.Occupied, RoomInfo.Dirty, RoomInfo.OutOfOrder];

    /// <summary>The dashboard of the user's hotel, or of the chosen one for a user of the whole network (FR-22).</summary>
    public async Task<DashboardView> GetDashboardAsync(Guid? hotelId, CancellationToken cancellationToken)
    {
        var id = hotelId ?? scope.HotelId ?? throw new InvalidRequestException("HotelId", "Вкажіть готель.");
        scope.EnsureIncludes(id);
        var hotel = await catalog.FindHotelAsync(id, cancellationToken) ?? throw new NotFoundException("Готель не знайдено.");

        var stays = await ToViewsAsync(await bookings.GetFrontDeskBookingsAsync(hotel.Id, hotel.Today, cancellationToken), cancellationToken);
        var rooms = (await inventory.GetHotelRoomsAsync(hotel.Id, cancellationToken)).Where(r => r.IsActive).ToList();

        return new DashboardView(
            hotel.Id,
            hotel.Name,
            hotel.Today,
            WithReadyRooms(stays.Where(s => s.Status == BookingInfo.Confirmed).ToList(), rooms),
            stays.Where(s => s.Status == BookingInfo.CheckedIn && s.CheckOutDate <= hotel.Today).ToList(),
            stays.Where(s => s.Status == BookingInfo.CheckedIn).OrderBy(s => s.RoomNumber, StringComparer.Ordinal).ToList(),
            RoomStatuses.ToDictionary(status => status, status => rooms.Count(r => r.Status == status)));
    }

    // UC-21: whether a clean room waits for each arrival. A pre-assigned room is Reserved for it; the others share the
    // free rooms of their category in the order of the list.
    private static List<StayView> WithReadyRooms(IReadOnlyList<StayView> arrivals, IReadOnlyList<RoomInfo> rooms)
    {
        var free = rooms.Where(r => r.Status == RoomInfo.Free)
            .GroupBy(r => r.RoomCategoryId)
            .ToDictionary(g => g.Key, g => g.Count());
        var result = new List<StayView>(arrivals.Count);
        foreach (var arrival in arrivals)
        {
            var ready = arrival.RoomId is not null;
            if (!ready && free.TryGetValue(arrival.RoomCategoryId, out var left) && left > 0)
            {
                free[arrival.RoomCategoryId] = left - 1;
                ready = true;
            }

            result.Add(arrival with { HasReadyRoom = ready });
        }

        return result;
    }

    /// <summary>The card of a stay: the booking, the guest, the room and the invoice.</summary>
    public async Task<StayView> GetAsync(Guid bookingId, CancellationToken cancellationToken)
        => (await ToViewsAsync([await FindBookingAsync(bookingId, cancellationToken)], cancellationToken)).Single();

    /// <summary>
    /// The rooms for the check-in of a booking (UC-12, step 2): the free ones of the hotel whose category holds the
    /// guests, the room pre-assigned to this booking, and the rooms of the booked category that wait for cleaning
    /// (UC-12 A1). Rooms of the booked category come first.
    /// </summary>
    public async Task<IReadOnlyList<RoomOption>> GetRoomOptionsAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var booking = await FindBookingAsync(bookingId, cancellationToken);
        var categories = (await catalog.GetCategoriesAsync(cancellationToken)).ToDictionary(c => c.Id);
        return (await inventory.GetHotelRoomsAsync(booking.HotelId, cancellationToken))
            .Where(r => r.IsActive && categories[r.RoomCategoryId].Capacity >= booking.GuestsCount)
            .Where(r => r.Status == RoomInfo.Free
                        || (r.Status == RoomInfo.Reserved && r.Id == booking.RoomId)
                        || (r.Status == RoomInfo.Dirty && r.RoomCategoryId == booking.RoomCategoryId))
            .Select(r => new RoomOption(
                r.Id, r.Number, r.Floor, r.RoomCategoryId, categories[r.RoomCategoryId].Name, r.Status,
                r.RoomCategoryId == booking.RoomCategoryId, r.Id == booking.RoomId))
            .OrderByDescending(o => o.IsReservedForThisBooking)
            .ThenByDescending(o => o.IsBookedCategory)
            .ThenBy(o => o.Status == RoomInfo.Dirty)
            .ThenBy(o => o.Floor)
            .ThenBy(o => o.Number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Pre-assigns a free room of the booked category on the arrival day (FR-19): the room becomes Reserved.</summary>
    public async Task<StayView> AssignRoomAsync(Guid bookingId, Guid roomId, CancellationToken cancellationToken)
    {
        var booking = await FindBookingAsync(bookingId, cancellationToken);
        var hotel = await HotelAsync(booking.HotelId, cancellationToken);
        var room = await FindRoomAsync(roomId, booking.HotelId, cancellationToken);

        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                await stays.AssignRoomAsync(booking.Id, room.Id, room.RoomCategoryId, hotel.Today, ct);
                await inventory.ReserveRoomAsync(room.Id, ct);
                await db.SaveChangesAsync(ct);
                return booking;
            },
            async ct => (await bookings.FindBookingAsync(booking.Id, ct))?.RoomId == room.Id,
            cancellationToken);

        logger.LogInformation("Room {RoomId} pre-assigned to booking {BookingId}.", room.Id, booking.Id);
        return await GetAsync(booking.Id, cancellationToken);
    }

    /// <summary>Removes the pre-assignment: the room becomes Free again.</summary>
    public async Task<StayView> UnassignRoomAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var booking = await FindBookingAsync(bookingId, cancellationToken);
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var roomId = (await bookings.FindBookingAsync(booking.Id, ct))?.RoomId;
                await stays.UnassignRoomAsync(booking.Id, ct);
                await inventory.ReleaseReservedRoomAsync(roomId!.Value, ct);
                await db.SaveChangesAsync(ct);
                return booking;
            },
            async ct => (await bookings.FindBookingAsync(booking.Id, ct))?.RoomId is null,
            cancellationToken);

        logger.LogInformation("Pre-assignment of booking {BookingId} removed.", booking.Id);
        return await GetAsync(booking.Id, cancellationToken);
    }

    /// <summary>
    /// Check-in (FR-19, UC-12): Confirmed → CheckedIn, the room → Occupied, the invoice opened with a line per night or
    /// synced with the nights if a prepayment opened it, in one transaction (UC-12, step 5). A room of another category
    /// is an upgrade at the price of the booked one (UC-12 A1); a guest without document data is not checked in
    /// (UC-12 A3).
    /// </summary>
    public async Task<StayView> CheckInAsync(Guid bookingId, Guid roomId, string? comment, CancellationToken cancellationToken)
    {
        var booking = await FindBookingAsync(bookingId, cancellationToken);
        var hotel = await HotelAsync(booking.HotelId, cancellationToken);
        var room = await FindRoomAsync(roomId, booking.HotelId, cancellationToken);
        var guest = await guests.FindGuestAsync(booking.GuestId, cancellationToken);
        if (guest is not { HasDocument: true })
        {
            throw new DomainException("Внесіть до профілю гостя тип і номер документа: без них заселення неможливе.");
        }

        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var current = await bookings.FindBookingAsync(booking.Id, ct) ?? throw NotFound();
                if (room.RoomCategoryId != current.RoomCategoryId)
                {
                    await stays.UpgradeAsync(
                        current.Id,
                        room.RoomCategoryId,
                        hotel.Today,
                        Text.OrNull(comment) ?? $"Заселення в номер {room.Number} іншої категорії за ціною заброньованої.",
                        ct);
                }

                await inventory.OccupyRoomAsync(room.Id, reservedForThisBooking: current.RoomId == room.Id, ct);
                await stays.CheckInAsync(current.Id, room.Id, room.RoomCategoryId, hotel.Today, ct);
                await invoices.OpenOrSyncAsync(current.Id, hotel.Id, current.CorporateClientId, current.Nights, ct);
                await db.SaveChangesAsync(ct);
                return current;
            },
            async ct => (await bookings.FindBookingAsync(booking.Id, ct))?.Status == BookingInfo.CheckedIn,
            cancellationToken);

        logger.LogInformation("Booking {BookingId} checked in to room {RoomId}.", booking.Id, room.Id);
        return await GetAsync(booking.Id, cancellationToken);
    }

    /// <summary>
    /// Check-out (FR-20, UC-13): CheckedIn → Completed, the room → Dirty, the invoice closed for new lines and the
    /// cleaning task created, in one transaction. A guest who leaves before the check-out date pays only the nights
    /// stayed, at least one (UC-13 A1), unless the hotel keeps them (<paramref name="keepUnusedNights"/>); an overpayment is then
    /// returned with a refund. An unpaid balance needs the confirmation of the hotel manager (UC-13 A2).
    /// </summary>
    public async Task<StayView> CheckOutAsync(Guid bookingId, bool confirmDebt, bool keepUnusedNights, CancellationToken cancellationToken)
    {
        var booking = await FindBookingAsync(bookingId, cancellationToken);
        var hotel = await HotelAsync(booking.HotelId, cancellationToken);

        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var current = await bookings.FindBookingAsync(booking.Id, ct) ?? throw NotFound();
                // The night that begins today is not used; a guest leaving on the arrival day still pays the first one.
                var lastCheckOut = hotel.Today > current.CheckInDate ? hotel.Today : current.CheckInDate.AddDays(1);
                var leavesEarly = current.Status == BookingInfo.CheckedIn && lastCheckOut < current.CheckOutDate;
                if (leavesEarly && !keepUnusedNights)
                {
                    var nights = await stays.ShortenStayAsync(current.Id, lastCheckOut, hotel.Today, ct);
                    await invoices.SyncNightsAsync(current.Id, hotel.Id, nights, ct);
                }

                await stays.CheckOutAsync(current.Id, ct);
                var invoice = await invoices.CloseAsync(current.Id, hotel.Id, ct);
                if (invoice.Balance > 0 && !(confirmDebt && currentUser.IsInRole(RoleCodes.HotelManager)))
                {
                    throw new DomainException(
                        $"За рахунком залишилося сплатити {invoice.Balance:0.00} грн. Внесіть оплату, або виселити гостя із "
                        + "заборгованістю може менеджер готелю.");
                }

                await inventory.VacateRoomAsync(current.RoomId!.Value, ct);
                await db.SaveChangesAsync(ct);
                return current;
            },
            async ct => (await bookings.FindBookingAsync(booking.Id, ct))?.Status == BookingInfo.Completed,
            cancellationToken);

        logger.LogInformation("Booking {BookingId} checked out.", booking.Id);
        return await GetAsync(booking.Id, cancellationToken);
    }

    /// <summary>The booking; one of another hotel is not found (FR-02).</summary>
    private async Task<BookingInfo> FindBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindBookingAsync(bookingId, cancellationToken);
        return booking is not null && scope.Includes(booking.HotelId) ? booking : throw NotFound();
    }

    private async Task<HotelInfo> HotelAsync(Guid hotelId, CancellationToken cancellationToken)
        => await catalog.FindHotelAsync(hotelId, cancellationToken) ?? throw new NotFoundException("Готель не знайдено.");

    // A room of the booking's hotel; a room of another hotel is not found.
    private async Task<RoomInfo> FindRoomAsync(Guid roomId, Guid hotelId, CancellationToken cancellationToken)
    {
        var room = await inventory.FindRoomAsync(roomId, cancellationToken);
        return room is not null && room.HotelId == hotelId ? room : throw new NotFoundException("Номер не знайдено в готелі бронювання.");
    }

    private async Task<IReadOnlyList<StayView>> ToViewsAsync(IReadOnlyList<BookingInfo> list, CancellationToken cancellationToken)
    {
        if (list.Count == 0)
        {
            return [];
        }

        var guestsById = (await guests.GetGuestsAsync(list.Select(b => b.GuestId).ToList(), cancellationToken)).ToDictionary(g => g.Id);
        var categories = (await catalog.GetCategoriesAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Name);
        var rooms = (await inventory.GetRoomsAsync(list.Select(b => b.RoomId).OfType<Guid>().ToList(), cancellationToken))
            .ToDictionary(r => r.Id, r => r.Number);
        var invoicesByBooking = await invoices.GetByBookingsAsync(list.Select(b => b.Id).ToList(), cancellationToken);

        return list
            .Select(b =>
            {
                var guest = guestsById[b.GuestId];
                var invoice = invoicesByBooking.GetValueOrDefault(b.Id);
                return new StayView(
                    b.Id,
                    b.Number,
                    b.Status,
                    b.HotelId,
                    b.GuestId,
                    guest.FullName,
                    guest.HasDocument,
                    b.RoomCategoryId,
                    categories[b.RoomCategoryId],
                    b.RoomId,
                    b.RoomId is { } roomId ? rooms.GetValueOrDefault(roomId) : null,
                    b.CheckInDate,
                    b.CheckOutDate,
                    b.GuestsCount,
                    b.TotalPrice,
                    invoice is null ? null : new StayInvoice(invoice.Id, invoice.Status, invoice.Total, invoice.Paid, invoice.Balance, invoice.IsClosed));
            })
            .ToList();
    }

    private static NotFoundException NotFound() => new("Бронювання не знайдено.");
}
