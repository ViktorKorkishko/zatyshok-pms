using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Notifications.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>A booking made by an operator for an existing guest profile (FR-12, UC-05).</summary>
/// <param name="ConfirmedByGuest">The guest has confirmed it: the booking is confirmed at once; otherwise it stays New (FR-13).</param>
public record NewBookingData(
    Guid HotelId,
    Guid RoomCategoryId,
    Guid GuestId,
    Guid? CorporateClientId,
    DateOnly CheckIn,
    DateOnly CheckOut,
    int GuestsCount,
    BookingSource Source,
    string? Wishes,
    bool ConfirmedByGuest);

/// <summary>A booking the guest makes on the portal for the own profile (FR-11, UC-04 step 4).</summary>
public record GuestBookingData(Guid HotelId, Guid RoomCategoryId, DateOnly CheckIn, DateOnly CheckOut, int GuestsCount, string? Wishes);

/// <summary>The fields of FR-14 that a change replaces; the hotel and the guest of a booking do not change.</summary>
public record BookingChangeData(DateOnly CheckIn, DateOnly CheckOut, Guid RoomCategoryId, int GuestsCount, string? Wishes);

/// <summary>Filters of the booking list (FR-18); null means "any". Dates are ranges with both ends included.</summary>
public record BookingFilter(
    Guid? HotelId,
    BookingStatus? Status,
    DateOnly? CheckInFrom,
    DateOnly? CheckInTo,
    DateOnly? CheckOutFrom,
    DateOnly? CheckOutTo,
    string? GuestLastName,
    BookingSource? Source,
    long? Number);

/// <summary>
/// A booking with the names that other modules own (hotel, category, guest, corporate client), read through their
/// contracts, for the list and the card (FR-18). The card also has the history (FR-17) and the letters to the guest.
/// </summary>
public record BookingView(
    Booking Booking,
    string HotelName,
    string RoomCategoryName,
    string GuestName,
    string? GuestPhone,
    string? GuestEmail,
    string? CorporateClientName)
{
    /// <summary>The letters about the booking with their delivery (UC-20, UC-22 A1); only in the card.</summary>
    public IReadOnlyList<BookingLetter> Letters { get; init; } = [];

    /// <summary>
    /// The names of the staff who wrote the history of the booking (UC-17); only in the card, and in the card of the
    /// guest every employee is «працівник готелю». An author who is not among them is the guest of the portal.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> AuthorNames { get; init; } = new Dictionary<Guid, string>();
}

/// <summary>A letter to the guest about the booking and how its delivery went (UC-22 A1).</summary>
/// <param name="Status">Pending, Sent or Failed.</param>
public record BookingLetter(string Type, string Status, int AttemptCount, DateTime CreatedAtUtc, DateTime? SentAtUtc);

/// <summary>
/// Bookings of the staff (FR-12 – FR-18, UC-05 – UC-07). Every operation that may take a room counts the rooms
/// under the rate lock of the pair «hotel – category», in one transaction with its change (12.8.2, figure 9.8):
/// of two requests for the last room one gets the booking, the other <see cref="NoAvailabilityException"/> (409).
/// The transaction is repeated after a deadlock or a lost connection (<see cref="ReliableTransactions"/>).
/// <para>
/// Every query is limited by the hotel scope (FR-02, 9.6): a receptionist books and sees only the own hotel. The
/// letters to the guest (FR-39) are queued by Notifications from the events of the booking, in the same transaction.
/// </para>
/// <para>
/// The «Own» methods are those of a guest signed in on the portal (FR-11, FR-14, FR-15, FR-18): the guest is the
/// profile of the signed-in account, never a value of the request, and a booking of another guest is not found.
/// </para>
/// </summary>
public class BookingService(
    ZatyshokDbContext db,
    IHotelScope scope,
    IRoomCatalog catalog,
    IRoomInventory inventory,
    IGuestDirectory guests,
    ILetterLog letterLog,
    IUserDirectory staff,
    TimeProvider time,
    ICurrentUser currentUser,
    ILogger<BookingService> logger)
{
    /// <summary>How an employee is named in the history of the booking that the guest sees.</summary>
    public const string HotelStaffName = "працівник готелю";

    // The author of the history records (FR-17): the signed-in operator; null is the system.
    private Guid? AuthorUserId => currentUser.UserId;

    /// <summary>
    /// Creates a booking for a guest by an operator (FR-12, UC-05): New, or Confirmed when the guest has confirmed it.
    /// The availability is checked in both cases, although a New booking holds no room (UC-05, step 5).
    /// </summary>
    public async Task<BookingView> CreateAsync(NewBookingData data, CancellationToken cancellationToken)
    {
        scope.EnsureIncludes(data.HotelId);
        if (data.Source == BookingSource.Portal)
        {
            throw new InvalidRequestException(nameof(NewBookingData.Source), "Джерело «Portal» — лише для бронювань, які гість створює на порталі.");
        }

        return await CreateCoreAsync(data, cancellationToken);
    }

    /// <summary>
    /// A booking of the signed-in guest on the portal (FR-11, UC-04 step 6): the availability is checked again under
    /// the rate lock, and the booking is created and confirmed at once, so the history has both records and the
    /// guest gets the letter with the terms.
    /// </summary>
    public async Task<BookingView> CreateOwnAsync(GuestBookingData data, CancellationToken cancellationToken)
    {
        var guestId = await OwnGuestIdAsync(cancellationToken);
        return await CreateCoreAsync(
            new NewBookingData(
                data.HotelId,
                data.RoomCategoryId,
                guestId,
                CorporateClientId: null,
                data.CheckIn,
                data.CheckOut,
                data.GuestsCount,
                BookingSource.Portal,
                data.Wishes,
                ConfirmedByGuest: true),
            cancellationToken);
    }

    private async Task<BookingView> CreateCoreAsync(NewBookingData data, CancellationToken cancellationToken)
    {
        var guest = await guests.FindGuestAsync(data.GuestId, cancellationToken) ?? throw new NotFoundException("Профіль гостя не знайдено.");
        if (data.CorporateClientId is { } corporateClientId)
        {
            var client = await guests.FindCorporateClientAsync(corporateClientId, cancellationToken)
                ?? throw new NotFoundException("Корпоративного клієнта не знайдено.");
            if (!client.IsActive)
            {
                throw new DomainException($"Корпоративного клієнта «{client.Name}» деактивовано.");
            }
        }

        var hotel = await FindActiveHotelAsync(data.HotelId, cancellationToken);
        EnsureCheckInIsNotInThePast(hotel, data.CheckIn);
        var category = await FindCategoryForNewStayAsync(data.RoomCategoryId, data.GuestsCount, cancellationToken);
        var deadline = await catalog.GetFreeCancellationUntilUtcAsync(hotel.Id, data.CheckIn, cancellationToken);

        // Created before the transaction: a repetition after a failed commit builds the same booking (10.2.2).
        var bookingId = Guid.NewGuid();
        var booking = await db.ExecuteInTransactionAsync(
            async ct =>
            {
                await inventory.LockRateAsync(hotel.Id, category.Id, ct);
                var prices = await GetPricesUnderLockAsync(hotel, category, data.CheckIn, data.CheckOut, null, ct);

                var now = Now();
                var created = new Booking(
                    hotel.Id,
                    category.Id,
                    guest.Id,
                    data.CorporateClientId,
                    data.CheckIn,
                    data.CheckOut,
                    data.GuestsCount,
                    data.Source,
                    Text.OrNull(data.Wishes),
                    prices,
                    deadline,
                    AuthorUserId,
                    now,
                    bookingId);
                created.AssignNumber(await NextNumberAsync(ct));
                if (data.ConfirmedByGuest)
                {
                    created.Confirm(AuthorUserId, now);
                }

                db.Bookings.Add(created);
                await db.SaveChangesAsync(ct);
                return created;
            },
            ct => db.Bookings.AnyAsync(b => b.Id == bookingId, ct),
            cancellationToken);

        logger.LogInformation(
            "Booking {BookingId} ({BookingNumber}) created in hotel {HotelId}: {RoomCategoryId}, {CheckIn}..{CheckOut}, status {Status}.",
            booking.Id, booking.Number, booking.HotelId, booking.RoomCategoryId, booking.CheckInDate, booking.CheckOutDate, booking.Status);
        return await GetAsync(bookingId, cancellationToken);
    }

    /// <summary>
    /// New → Confirmed (FR-13, UC-06 A2): a New booking holds no room, so the rooms are counted again under the
    /// rate lock; without a free room the confirmation is rejected (409).
    /// </summary>
    public async Task<BookingView> ConfirmAsync(Guid id, CancellationToken cancellationToken)
    {
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var booking = await FindAsync(id, ct);
                booking.EnsureCanConfirm();

                var hotel = await FindHotelAsync(booking.HotelId, ct);
                var category = await FindCategoryAsync(booking.RoomCategoryId, ct);
                await inventory.LockRateAsync(booking.HotelId, booking.RoomCategoryId, ct);
                await EnsureAvailableAsync(hotel, category, booking.CheckInDate, booking.CheckOutDate, booking.Id, ct);

                booking.Confirm(AuthorUserId, Now());
                await db.SaveChangesAsync(ct);
                return booking;
            },
            ct => db.Bookings.AnyAsync(b => b.Id == id && b.Status == BookingStatus.Confirmed, ct),
            cancellationToken);

        logger.LogInformation("Booking {BookingId} confirmed.", id);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Replaces the dates, the category, the number of guests and the wishes of a New or Confirmed booking (FR-14,
    /// UC-06). New dates or a new category are checked under the rate lock of the new pair, with the booking's own
    /// nights freed (UC-06, step 3). Nights that stay keep their price (a tariff change does not touch existing
    /// bookings, UC-11); new nights and a new category take the current tariff. A new check-in moves the
    /// cancellation deadline (FR-15). The history gets the old and new value of every changed field.
    /// </summary>
    public Task<BookingView> ChangeAsync(Guid id, BookingChangeData data, CancellationToken cancellationToken)
        => ChangeCoreAsync(id, data, ownerGuestId: null, cancellationToken);

    /// <summary>The same change of an own booking by the guest on the portal (FR-14, UC-06).</summary>
    public async Task<BookingView> ChangeOwnAsync(Guid id, BookingChangeData data, CancellationToken cancellationToken)
        => await ChangeCoreAsync(id, data, await OwnGuestIdAsync(cancellationToken), cancellationToken);

    private async Task<BookingView> ChangeCoreAsync(Guid id, BookingChangeData data, Guid? ownerGuestId, CancellationToken cancellationToken)
    {
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var booking = await FindAsync(id, ownerGuestId, ct);
                booking.EnsureCanChange();

                var hotel = await FindHotelAsync(booking.HotelId, ct);
                var categoryChanged = data.RoomCategoryId != booking.RoomCategoryId;
                var datesChanged = data.CheckIn != booking.CheckInDate || data.CheckOut != booking.CheckOutDate;

                // A check-in that stays as it is may already be today or (before the no-show mark) yesterday.
                if (data.CheckIn != booking.CheckInDate)
                {
                    EnsureCheckInIsNotInThePast(hotel, data.CheckIn);
                }

                var category = categoryChanged
                    ? await FindCategoryForNewStayAsync(data.RoomCategoryId, data.GuestsCount, ct)
                    : await FindCategoryAsync(data.RoomCategoryId, ct);
                EnsureHoldsTheGuests(category, data.GuestsCount);

                var now = Now();
                if (categoryChanged || datesChanged)
                {
                    await inventory.LockRateAsync(hotel.Id, category.Id, ct);
                    var prices = await GetPricesUnderLockAsync(hotel, category, data.CheckIn, data.CheckOut, booking.Id, ct);
                    if (!categoryChanged)
                    {
                        prices = KeepPricesOfStayingNights(booking, prices);
                    }

                    if (datesChanged)
                    {
                        var deadline = await catalog.GetFreeCancellationUntilUtcAsync(hotel.Id, data.CheckIn, ct);
                        booking.ChangeDates(data.CheckIn, data.CheckOut, prices, deadline, AuthorUserId, now);
                    }

                    booking.ChangeCategory(category.Id, prices, AuthorUserId, now);
                }

                booking.ChangeGuestsCount(data.GuestsCount, AuthorUserId, now);
                booking.ChangeWishes(Text.OrNull(data.Wishes), AuthorUserId, now);
                await db.SaveChangesAsync(ct);
                return booking;
            },
            // A repeated change sets the same values again and changes nothing, so it may simply run again.
            _ => Task.FromResult(false),
            cancellationToken);

        logger.LogInformation("Booking {BookingId} changed.", id);
        return await GetCoreAsync(id, ownerGuestId, cancellationToken);
    }

    /// <summary>
    /// New or Confirmed → Cancelled by an operator, with a reason, at any time before check-in (FR-15, UC-07). A
    /// pre-assigned room returns to Free. Cancelling frees rooms, so no rate lock is taken.
    /// </summary>
    public async Task<BookingView> CancelAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var booking = await FindAsync(id, ct);
                var roomId = booking.RoomId;

                booking.Cancel(reason, byGuest: false, AuthorUserId, Now());
                if (roomId is { } room)
                {
                    await inventory.ReleaseReservedRoomAsync(room, ct);
                }

                await db.SaveChangesAsync(ct);
                return booking;
            },
            ct => db.Bookings.AnyAsync(b => b.Id == id && b.Status == BookingStatus.Cancelled, ct),
            cancellationToken);

        logger.LogInformation("Booking {BookingId} cancelled by an operator.", id);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// The guest cancels an own New or Confirmed booking on the portal, without a reason, but only before the free
    /// cancellation deadline (FR-15, UC-07). Later the guest is sent to the hotel with its contacts (UC-07 A1).
    /// </summary>
    public async Task<BookingView> CancelOwnAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerGuestId = await OwnGuestIdAsync(cancellationToken);
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var booking = await FindAsync(id, ownerGuestId, ct);
                var now = Now();
                if (booking.Status is BookingStatus.New or BookingStatus.Confirmed && now >= booking.FreeCancellationUntilUtc)
                {
                    throw new DomainException(TooLateToCancel(booking, await FindHotelAsync(booking.HotelId, ct)));
                }

                var roomId = booking.RoomId;
                booking.Cancel(null, byGuest: true, AuthorUserId, now);
                if (roomId is { } room)
                {
                    await inventory.ReleaseReservedRoomAsync(room, ct);
                }

                await db.SaveChangesAsync(ct);
                return booking;
            },
            ct => db.Bookings.AnyAsync(b => b.Id == id && b.Status == BookingStatus.Cancelled, ct),
            cancellationToken);

        logger.LogInformation("Booking {BookingId} cancelled by the guest.", id);
        return await GetCoreAsync(id, ownerGuestId, cancellationToken);
    }

    /// <summary>The card of a booking (FR-18): the booking with its nights, history (FR-17) and the names of other modules.</summary>
    public Task<BookingView> GetAsync(Guid id, CancellationToken cancellationToken)
        => GetCoreAsync(id, ownerGuestId: null, cancellationToken);

    /// <summary>The card of an own booking of the guest, with its history (FR-17, FR-18).</summary>
    public async Task<BookingView> GetOwnAsync(Guid id, CancellationToken cancellationToken)
        => await GetCoreAsync(id, await OwnGuestIdAsync(cancellationToken), cancellationToken);

    /// <summary>The own bookings of the guest (FR-18, UC-20), the latest check-ins first.</summary>
    public async Task<PagedList<BookingView>> ListOwnAsync(BookingStatus? status, PageRequest page, CancellationToken cancellationToken)
    {
        var guestId = await OwnGuestIdAsync(cancellationToken);
        var query = db.Bookings.AsNoTracking().IgnoreAutoIncludes().Where(b => b.GuestId == guestId);
        if (status is { } wanted)
        {
            query = query.Where(b => b.Status == wanted);
        }

        var bookings = await query
            .OrderByDescending(b => b.CheckInDate).ThenByDescending(b => b.Number)
            .ToPagedListAsync(page, cancellationToken);

        var views = await ToViewsAsync(bookings.Items, cancellationToken);
        return new PagedList<BookingView>(views, bookings.Page, bookings.PageSize, bookings.TotalCount);
    }

    private async Task<BookingView> GetCoreAsync(Guid id, Guid? ownerGuestId, CancellationToken cancellationToken)
    {
        var booking = await Owned(Scoped(db.Bookings.AsNoTracking()), ownerGuestId)
            .Include(b => b.History)
            .AsSplitQuery()
            .SingleOrDefaultAsync(b => b.Id == id, cancellationToken)
            ?? throw NotFound();

        var letters = await letterLog.GetBookingLettersAsync(booking.Id, cancellationToken);
        var authors = await staff.GetStaffAsync(booking.History.Select(h => h.AuthorUserId).OfType<Guid>().ToList(), cancellationToken);

        // The guest sees that the hotel changed the booking, not who of the staff did it.
        return (await ToViewsAsync([booking], cancellationToken)).Single() with
        {
            Letters = letters.Select(l => new BookingLetter(l.Type, l.Status, l.AttemptCount, l.CreatedAtUtc, l.SentAtUtc)).ToList(),
            AuthorNames = authors.ToDictionary(a => a.Id, a => ownerGuestId is null ? a.FullName : HotelStaffName),
        };
    }

    /// <summary>
    /// The booking list (FR-18) with filters by hotel, status, check-in and check-out dates, the guest's last name
    /// (its beginning, ignoring case), source and number; the nearest check-ins first.
    /// </summary>
    public async Task<PagedList<BookingView>> ListAsync(BookingFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        // The list shows no nights; their automatic loading is for the methods that rebuild them.
        var query = Scoped(db.Bookings.AsNoTracking().IgnoreAutoIncludes());
        if (filter.HotelId is { } hotelId)
        {
            scope.EnsureIncludes(hotelId);
            query = query.Where(b => b.HotelId == hotelId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(b => b.Status == status);
        }

        if (filter.CheckInFrom is { } checkInFrom)
        {
            query = query.Where(b => b.CheckInDate >= checkInFrom);
        }

        if (filter.CheckInTo is { } checkInTo)
        {
            query = query.Where(b => b.CheckInDate <= checkInTo);
        }

        if (filter.CheckOutFrom is { } checkOutFrom)
        {
            query = query.Where(b => b.CheckOutDate >= checkOutFrom);
        }

        if (filter.CheckOutTo is { } checkOutTo)
        {
            query = query.Where(b => b.CheckOutDate <= checkOutTo);
        }

        if (filter.Source is { } source)
        {
            query = query.Where(b => b.Source == source);
        }

        if (filter.Number is { } number)
        {
            query = query.Where(b => b.Number == number);
        }

        if (!string.IsNullOrWhiteSpace(filter.GuestLastName))
        {
            // The profiles are in another module (9.4.1, rule 1): it finds the guests, the bookings are filtered by their ids.
            var guestIds = (await guests.FindGuestIdsByLastNameAsync(filter.GuestLastName, cancellationToken)).ToArray();
            query = query.Where(b => guestIds.Contains(b.GuestId));
        }

        var bookings = await query
            .OrderBy(b => b.CheckInDate).ThenBy(b => b.Number)
            .ToPagedListAsync(page, cancellationToken);

        var views = await ToViewsAsync(bookings.Items, cancellationToken);
        return new PagedList<BookingView>(views, bookings.Page, bookings.PageSize, bookings.TotalCount);
    }

    /// <summary>
    /// Counts the free rooms of the pair for every night of the period under the rate lock the caller holds
    /// (listing 12.1) and returns the prices of the nights; <see cref="NoAvailabilityException"/> when a night has no
    /// free room or the pair has no tariff.
    /// </summary>
    private async Task<IReadOnlyList<NightPrice>> GetPricesUnderLockAsync(
        HotelInfo hotel, RoomCategoryInfo category, DateOnly checkIn, DateOnly checkOut, Guid? excludedBookingId, CancellationToken cancellationToken)
    {
        var prices = (await catalog.GetNightPricesAsync([hotel.Id], [category.Id], checkIn, checkOut, cancellationToken)).SingleOrDefault()
            ?? throw new DomainException($"У готелі «{hotel.Name}» немає тарифу для категорії «{category.Name}»: її не можна забронювати.");

        await EnsureAvailableAsync(hotel, category, checkIn, checkOut, excludedBookingId, cancellationToken);
        return prices.Nights;
    }

    private Task EnsureAvailableAsync(
        HotelInfo hotel, RoomCategoryInfo category, DateOnly checkIn, DateOnly checkOut, Guid? excludedBookingId, CancellationToken cancellationToken)
        => CategoryAvailability.EnsureAvailableAsync(db, inventory, hotel, category, checkIn, checkOut, excludedBookingId, cancellationToken);

    // Nights that stay in a changed period keep the price of the booking time (UC-11); the others take the tariff.
    private static IReadOnlyList<NightPrice> KeepPricesOfStayingNights(Booking booking, IReadOnlyList<NightPrice> tariff)
    {
        var kept = booking.Nights.ToDictionary(n => n.Night, n => n.Price);
        return tariff.Select(n => kept.TryGetValue(n.Night, out var price) ? n with { Price = price } : n).ToList();
    }

    /// <summary>The next number of the BookingNumbers sequence, taken before the insert so that the letter can show it.</summary>
    private async Task<long> NextNumberAsync(CancellationToken cancellationToken)
        => await db.Database
            .SqlQuery<long>($"""SELECT nextval('bookings."BookingNumbers"') AS "Value" """)
            .SingleAsync(cancellationToken);

    private async Task<HotelInfo> FindHotelAsync(Guid hotelId, CancellationToken cancellationToken)
        => await catalog.FindHotelAsync(hotelId, cancellationToken) ?? throw new NotFoundException("Готель не знайдено.");

    private async Task<HotelInfo> FindActiveHotelAsync(Guid hotelId, CancellationToken cancellationToken)
    {
        var hotel = await FindHotelAsync(hotelId, cancellationToken);
        if (!hotel.IsActive)
        {
            throw new DomainException($"Готель «{hotel.Name}» деактивовано: він не приймає бронювань.");
        }

        return hotel;
    }

    private async Task<RoomCategoryInfo> FindCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
        => (await catalog.GetCategoriesAsync(cancellationToken)).SingleOrDefault(c => c.Id == categoryId)
           ?? throw new NotFoundException("Категорію номерів не знайдено.");

    /// <summary>A category that a new stay may take: active and holding the guests (FR-05, FR-10).</summary>
    private async Task<RoomCategoryInfo> FindCategoryForNewStayAsync(Guid categoryId, int guestsCount, CancellationToken cancellationToken)
    {
        var category = await FindCategoryAsync(categoryId, cancellationToken);
        if (!category.IsActive)
        {
            throw new DomainException($"Категорію «{category.Name}» деактивовано: її номери не продаються.");
        }

        EnsureHoldsTheGuests(category, guestsCount);
        return category;
    }

    private static void EnsureHoldsTheGuests(RoomCategoryInfo category, int guestsCount)
    {
        if (category.Capacity < guestsCount)
        {
            throw new InvalidRequestException(
                nameof(NewBookingData.GuestsCount),
                $"Кількість гостей перевищує місткість категорії «{category.Name}» ({category.Capacity}).");
        }
    }

    // FR-10: the check-in is not earlier than today of the hotel (NFR-20).
    private static void EnsureCheckInIsNotInThePast(HotelInfo hotel, DateOnly checkIn)
    {
        if (checkIn < hotel.Today)
        {
            throw new InvalidRequestException(
                nameof(NewBookingData.CheckIn),
                $"Дата заїзду не може бути ранішою за поточну дату готелю «{hotel.Name}» ({hotel.Today:dd.MM.yyyy}).");
        }
    }

    private async Task<IReadOnlyList<BookingView>> ToViewsAsync(IReadOnlyList<Booking> bookings, CancellationToken cancellationToken)
    {
        if (bookings.Count == 0)
        {
            return [];
        }

        var hotels = (await catalog.GetHotelsAsync(bookings.Select(b => b.HotelId).ToList(), cancellationToken)).ToDictionary(h => h.Id);
        var categories = (await catalog.GetCategoriesAsync(cancellationToken)).ToDictionary(c => c.Id);
        var guestsById = (await guests.GetGuestsAsync(bookings.Select(b => b.GuestId).ToList(), cancellationToken)).ToDictionary(g => g.Id);
        var clients = new Dictionary<Guid, CorporateClientInfo?>();
        foreach (var clientId in bookings.Select(b => b.CorporateClientId).OfType<Guid>().Distinct())
        {
            clients[clientId] = await guests.FindCorporateClientAsync(clientId, cancellationToken);
        }

        return bookings
            .Select(b =>
            {
                var guest = guestsById[b.GuestId];
                return new BookingView(
                    b,
                    hotels[b.HotelId].Name,
                    categories[b.RoomCategoryId].Name,
                    guest.FullName,
                    guest.Phone,
                    guest.Email,
                    b.CorporateClientId is { } clientId ? clients[clientId]?.Name : null);
            })
            .ToList();
    }

    // The hotel scope (9.6): the only place the booking queries are limited to the user's hotel.
    private IQueryable<Booking> Scoped(IQueryable<Booking> bookings)
        => scope.HotelId is { } hotelId ? bookings.Where(b => b.HotelId == hotelId) : bookings;

    // The bookings of the guest of the portal; null is a staff request, limited by the hotel scope only.
    private static IQueryable<Booking> Owned(IQueryable<Booking> bookings, Guid? ownerGuestId)
        => ownerGuestId is { } guestId ? bookings.Where(b => b.GuestId == guestId) : bookings;

    private Task<Booking> FindAsync(Guid id, CancellationToken cancellationToken) => FindAsync(id, ownerGuestId: null, cancellationToken);

    private async Task<Booking> FindAsync(Guid id, Guid? ownerGuestId, CancellationToken cancellationToken)
        => await Owned(Scoped(db.Bookings), ownerGuestId).SingleOrDefaultAsync(b => b.Id == id, cancellationToken) ?? throw NotFound();

    /// <summary>The profile of the signed-in guest (UC-01): a portal account without one cannot book.</summary>
    private async Task<Guid> OwnGuestIdAsync(CancellationToken cancellationToken)
    {
        var guestId = currentUser.UserId is { } userId ? await guests.FindGuestIdByUserAsync(userId, cancellationToken) : null;
        return guestId ?? throw new NotFoundException("Профіль гостя не знайдено.");
    }

    // UC-07 A1: after the deadline only the hotel cancels; the guest gets its contacts.
    private static string TooLateToCancel(Booking booking, HotelInfo hotel)
    {
        var deadline = TimeZones.ToLocal(booking.FreeCancellationUntilUtc, hotel.TimeZoneId);
        var contacts = string.Join(", ", new[] { hotel.Phone, hotel.Email }.Where(c => !string.IsNullOrWhiteSpace(c)));
        return $"Граничний термін безкоштовного скасування минув ({deadline:HH\\:mm dd.MM.yyyy} за часом готелю). "
            + $"Скасувати бронювання можна лише через готель «{hotel.Name}»" + (contacts.Length > 0 ? $": {contacts}." : ".");
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private static NotFoundException NotFound() => new("Бронювання не знайдено.");
}
