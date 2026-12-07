using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration;

/// <summary>
/// The dispatcher of 9.4.2 on a real database: the handlers run inside SaveChanges, in the transaction of
/// the operation, so their rows are saved with it, and a failing handler leaves nothing saved (NFR-04, АР-05).
/// </summary>
public class DomainEventDispatcherTests(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task HandlerRowsAreSavedTogetherWithTheOperation()
    {
        await using var provider = BuildServices(services => services.AddScoped<IDomainEventHandler<BookingConfirmed>, LetterHandler>());
        var booking = await SaveConfirmedBookingAsync(provider);

        await using var db = database.CreateDbContext();
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == booking);
        Assert.Equal("Test", letter.Type);
        Assert.True(await db.Bookings.AnyAsync(b => b.Id == booking));
    }

    [Fact]
    public async Task FailingHandlerLeavesNothingSaved()
    {
        await using var provider = BuildServices(services =>
        {
            services.AddScoped<IDomainEventHandler<BookingConfirmed>, LetterHandler>();
            services.AddScoped<IDomainEventHandler<BookingConfirmed>, FailingHandler>();
        });

        var bookingId = Guid.Empty;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SaveConfirmedBookingAsync(provider, id => bookingId = id));

        await using var db = database.CreateDbContext();
        Assert.NotEqual(Guid.Empty, bookingId);
        Assert.False(await db.Bookings.AnyAsync(b => b.Id == bookingId));
        Assert.False(await db.OutboxMessages.AnyAsync(m => m.RelatedEntityId == bookingId));
    }

    [Fact]
    public async Task EventWithoutHandlersIsDropped()
    {
        await using var provider = BuildServices(_ => { });

        var booking = await SaveConfirmedBookingAsync(provider);

        await using var db = database.CreateDbContext();
        Assert.True(await db.Bookings.AnyAsync(b => b.Id == booking));
    }

    [Fact]
    public async Task SynchronousSaveOfAnEntityWithEventsIsRejected()
    {
        await using var provider = BuildServices(services => services.AddScoped<IDomainEventHandler<BookingConfirmed>, LetterHandler>());
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZatyshokDbContext>();
        var hotel = await TestData.CreateHotelAsync(db);
        var booking = TestData.NewBooking(hotel, hotel.Today.AddDays(10));
        booking.Confirm(null, DateTime.UtcNow);
        db.Bookings.Add(booking);

        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    private ServiceProvider BuildServices(Action<IServiceCollection> addHandlers)
    {
        var services = new ServiceCollection();
        services.AddDbContext<ZatyshokDbContext>((scope, options) => options
            .UseZatyshokNpgsql(database.ConnectionString)
            .AddDomainEventDispatcher(scope));
        addHandlers(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>Saves a hotel, then a confirmed booking of it in one SaveChanges; returns the booking id.</summary>
    private static async Task<Guid> SaveConfirmedBookingAsync(ServiceProvider provider, Action<Guid>? created = null)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ZatyshokDbContext>();
        var hotel = await TestData.CreateHotelAsync(db);

        var booking = TestData.NewBooking(hotel, hotel.Today.AddDays(10));
        created?.Invoke(booking.Id);
        booking.Confirm(null, DateTime.UtcNow);
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    /// <summary>Queues a letter through the context of the scope, like the handlers of Notifications.</summary>
    private sealed class LetterHandler(ZatyshokDbContext db) : IDomainEventHandler<BookingConfirmed>
    {
        public Task HandleAsync(BookingConfirmed domainEvent, CancellationToken cancellationToken)
        {
            db.OutboxMessages.Add(new OutboxMessage(
                "Test", "guest@example.com", "Тема", "Текст", domainEvent.OccurredAtUtc, "Booking", domainEvent.Booking.BookingId));
            return Task.CompletedTask;
        }
    }

    private sealed class FailingHandler : IDomainEventHandler<BookingConfirmed>
    {
        public Task HandleAsync(BookingConfirmed domainEvent, CancellationToken cancellationToken)
            => throw new InvalidOperationException("The handler failed.");
    }
}
