using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings.Events;
using static Zatyshok.Tests.Modules.Bookings.BookingTestData;

namespace Zatyshok.Tests.Modules.Bookings;

/// <summary>Domain events of a booking (table 9.7): which methods add them, what they carry and that each is taken once.</summary>
public class BookingEventTests
{
    private const long Number = 100042;

    [Fact]
    public void ConfirmAddsBookingConfirmedWithTheDetailsForTheLetter()
    {
        var booking = NewBooking();
        booking.AssignNumber(Number);

        booking.Confirm(OperatorId, Now);

        var confirmed = Assert.IsType<BookingConfirmed>(Assert.Single(booking.TakeDomainEvents()));
        Assert.Equal(Now, confirmed.OccurredAtUtc);
        Assert.Equal(
            new BookingDetails(booking.Id, Number, HotelId, StandardId, GuestId, CheckIn, CheckOut, 2, 5000m, Deadline),
            confirmed.Booking);
    }

    [Fact]
    public void CreatingABookingAddsNoEvent()
    {
        // A New booking holds no room and gets no letter until it is confirmed (UC-05, step 6).
        Assert.Empty(NewBooking().TakeDomainEvents());
    }

    [Fact]
    public void EventsAreTakenOnce()
    {
        var booking = NewBooking();
        booking.Confirm(OperatorId, Now);

        Assert.Single(booking.TakeDomainEvents());
        Assert.Empty(booking.TakeDomainEvents());
    }

    [Theory]
    [InlineData(BookingStatus.New, false)]
    [InlineData(BookingStatus.Confirmed, true)]
    public void CancelAddsBookingCancelled(BookingStatus status, bool wasConfirmed)
    {
        var booking = InStatus(status);
        booking.TakeDomainEvents();

        booking.Cancel("  Гість передумав ", byGuest: false, OperatorId, Now);

        var cancelled = Assert.IsType<BookingCancelled>(Assert.Single(booking.TakeDomainEvents()));
        Assert.Equal(wasConfirmed, cancelled.WasConfirmed);
        Assert.Equal("Гість передумав", cancelled.Reason);
        Assert.False(cancelled.ByGuest);
        Assert.Equal(booking.Id, cancelled.Booking.BookingId);
    }

    [Fact]
    public void CancelByGuestIsMarkedInTheEvent()
    {
        var booking = InStatus(BookingStatus.Confirmed);
        booking.TakeDomainEvents();

        booking.Cancel(null, byGuest: true, GuestUserId, Deadline.AddMinutes(-1));

        var cancelled = Assert.IsType<BookingCancelled>(Assert.Single(booking.TakeDomainEvents()));
        Assert.True(cancelled.ByGuest);
        Assert.Null(cancelled.Reason);
    }

    [Fact]
    public void SeveralChangesOfOneSaveGiveOneBookingChangedWithAllFields()
    {
        var booking = InStatus(BookingStatus.Confirmed);
        booking.TakeDomainEvents();
        var newCheckOut = CheckOut.AddDays(1);

        booking.ChangeDates(CheckIn, newCheckOut, Nights(CheckIn, newCheckOut), Deadline, OperatorId, Now);
        booking.ChangeGuestsCount(1, OperatorId, Now);
        booking.ChangeWishes("Високий поверх", OperatorId, Now);

        var changed = Assert.IsType<BookingChanged>(Assert.Single(booking.TakeDomainEvents()));
        Assert.True(changed.IsConfirmed);
        Assert.Equal(["CheckOutDate", "TotalPrice", "GuestsCount", "Wishes"], changed.ChangedFields);

        // The details are those after the last change.
        Assert.Equal(newCheckOut, changed.Booking.CheckOutDate);
        Assert.Equal(7500m, changed.Booking.TotalPrice);
        Assert.Equal(1, changed.Booking.GuestsCount);
    }

    [Fact]
    public void ChangeOfCategoryAddsBookingChanged()
    {
        var booking = InStatus(BookingStatus.New);

        booking.ChangeCategory(SuiteId, Nights(CheckIn, CheckOut, SuitePrice), OperatorId, Now);

        var changed = Assert.IsType<BookingChanged>(Assert.Single(booking.TakeDomainEvents()));
        Assert.False(changed.IsConfirmed);
        Assert.Equal(["RoomCategoryId", "TotalPrice"], changed.ChangedFields);
        Assert.Equal(SuiteId, changed.Booking.RoomCategoryId);
    }

    [Fact]
    public void ChangeThatChangesNothingAddsNoEvent()
    {
        var booking = InStatus(BookingStatus.Confirmed);
        booking.TakeDomainEvents();

        booking.ChangeDates(CheckIn, CheckOut, Nights(CheckIn, CheckOut), Deadline, OperatorId, Now);
        booking.ChangeGuestsCount(2, OperatorId, Now);
        booking.ChangeWishes("Тихий номер", OperatorId, Now);
        booking.ChangeCategory(StandardId, Nights(CheckIn, CheckOut), OperatorId, Now);

        Assert.Empty(booking.TakeDomainEvents());
    }

    [Fact]
    public void RejectedTransitionAddsNoEvent()
    {
        var booking = InStatus(BookingStatus.Completed);
        booking.TakeDomainEvents();

        Assert.ThrowsAny<Exception>(() => booking.Cancel("Причина", byGuest: false, OperatorId, Now));

        Assert.Empty(booking.TakeDomainEvents());
    }

    [Fact]
    public void NumberIsAssignedOnceAndIsPositive()
    {
        var booking = NewBooking();

        Assert.Throws<ArgumentOutOfRangeException>(() => booking.AssignNumber(0));
        booking.AssignNumber(Number);
        Assert.Equal(Number, booking.Number);
        Assert.Throws<InvalidOperationException>(() => booking.AssignNumber(Number + 1));
    }
}
