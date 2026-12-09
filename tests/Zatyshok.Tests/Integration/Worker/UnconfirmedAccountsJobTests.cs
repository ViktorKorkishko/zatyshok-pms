using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// The guest accounts not confirmed in 24 hours (UC-01 A2): deleted with their profile and tokens, written to the
/// audit log; a profile that bookings refer to stays without the account; younger and confirmed accounts stay.
/// </summary>
[Trait("Category", "Integration")]
public class UnconfirmedAccountsJobTests(WorkerFixture worker) : IClassFixture<WorkerFixture>
{
    [Fact]
    public async Task AccountNotConfirmedIn24HoursIsDeletedWithItsProfile()
    {
        var expired = await RegisterAsync(TimeSpan.FromHours(25));
        var young = await RegisterAsync(TimeSpan.FromHours(23));
        var confirmed = await RegisterAsync(TimeSpan.FromHours(25), confirm: true);

        await RunAsync();

        await using var db = worker.CreateDbContext();
        Assert.False(await db.Users.AnyAsync(u => u.Id == expired.User.Id));
        Assert.False(await db.Guests.AnyAsync(g => g.Id == expired.Guest.Id));
        Assert.False(await db.AccountTokens.AnyAsync(t => t.UserId == expired.User.Id));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == expired.User.Id && a.Action == AuditAction.Delete && a.UserId == null));

        Assert.True(await db.Guests.AnyAsync(g => g.Id == young.Guest.Id && g.UserId == young.User.Id));
        Assert.True(await db.Users.AnyAsync(u => u.Id == confirmed.User.Id));
    }

    [Fact]
    public async Task ProfileWithABookingStaysWithoutTheAccount()
    {
        var expired = await RegisterAsync(TimeSpan.FromHours(30));
        await using (var db = worker.CreateDbContext())
        {
            // An operator found the new profile and booked for it (UC-05).
            var hotel = await TestData.CreateHotelAsync(db);
            db.Bookings.Add(TestData.NewBooking(hotel.Hotel, hotel.Category, expired.Guest, hotel.Today.AddDays(3)));
            await db.SaveChangesAsync();
        }

        await RunAsync();

        await using var check = worker.CreateDbContext();
        Assert.False(await check.Users.AnyAsync(u => u.Id == expired.User.Id));
        var profile = await check.Guests.SingleAsync(g => g.Id == expired.Guest.Id);
        Assert.Null(profile.UserId);
        Assert.True(await check.Bookings.AnyAsync(b => b.GuestId == profile.Id));
    }

    private async Task RunAsync()
        => await worker.RunAsync(s => s.GetRequiredService<UnconfirmedAccountsJob>().RunAsync(CancellationToken.None));

    /// <summary>A guest account registered <paramref name="ago"/>, with its profile and confirmation token (UC-01).</summary>
    private async Task<(User User, Guest Guest)> RegisterAsync(TimeSpan ago, bool confirm = false)
    {
        await using var db = worker.CreateDbContext();
        var registeredAt = DateTime.UtcNow - ago;
        var roleId = await db.Roles.Where(r => r.Code == RoleCodes.Guest).Select(r => r.Id).SingleAsync();
        var user = User.RegisterGuest($"guest.{TestData.Unique()}@example.com", "!test", roleId, registeredAt);
        if (confirm)
        {
            user.ConfirmEmail();
        }

        var guest = new Guest { UserId = user.Id, LastName = "Ткаченко", FirstName = "Оксана", Email = user.Email, CreatedAtUtc = registeredAt };
        db.Users.Add(user);
        db.Guests.Add(guest);
        db.AccountTokens.Add(new AccountToken
        {
            UserId = user.Id,
            Purpose = AccountTokenPurpose.EmailConfirmation,
            TokenHash = "hash-" + TestData.Unique(),
            CreatedAtUtc = registeredAt,
            ExpiresAtUtc = registeredAt + AccountService.EmailConfirmationLifetime,
        });
        await db.SaveChangesAsync();
        return (user, guest);
    }
}
