using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Identity;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/users and /api/v1/roles (FR-03, UC-10): staff accounts with a temporary password sent by email, the
/// scope rule of hotel-bound roles (UC-10 A1), blocking with the end of the sessions and the reset of the password.
/// The requests of <see cref="ApiFixture.Client"/> are made by the seeded user 3, so that account is the "own" one.
/// </summary>
[Trait("Category", "Integration")]
public partial class UsersApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/users";
    private const string NewPassword = "Власний-пароль-2027";

    [Fact]
    public async Task NewAccountGetsATemporaryPasswordByEmailThatMustBeChangedFirst()
    {
        var email = $"Staff.{TestData.Unique()}@Zatyshok.ua";

        var response = await api.Client.PostJsonAsync(Url, new { email, fullName = " Гнатюк Олена Василівна ", role = RoleCodes.Receptionist, hotelId = Seed.Lviv });
        var created = await response.ReadAsync<StaffAccountResponse>(HttpStatusCode.Created);

        Assert.Equal($"/api/v1/users/{created.Id}", response.Headers.Location?.AbsolutePath);
        Assert.Equal(
            (email.ToLowerInvariant(), "Гнатюк Олена Василівна", RoleCodes.Receptionist, "Оператор рецепції", Seed.Lviv, UserStatus.Active, true),
            (created.Email, created.FullName, created.Role, created.RoleName, created.HotelId, created.Status, created.MustChangePassword));

        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == created.Id);
        Assert.Equal(("TemporaryPassword", created.Email, "Ваш обліковий запис – Затишок"), (letter.Type, letter.Recipient, letter.Subject));
        Assert.Contains("http://localhost:5174/login", letter.Body);
        var temporary = TemporaryPasswordOf(letter.Body);
        Assert.Equal(12, temporary.Length);
        Assert.DoesNotContain(temporary, (await db.Users.SingleAsync(u => u.Id == created.Id)).PasswordHash);

        var session = await LoginAsync(created.Email, temporary);
        Assert.True(session.User.MustChangePassword);
        var changed = await (await Bearer(session.AccessToken).PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = temporary, newPassword = NewPassword }))
            .ReadAsync<SessionResponse>();
        Assert.Equal((false, Seed.Lviv), (changed.User.MustChangePassword, changed.User.HotelId));
    }

    [Theory]
    [InlineData(RoleCodes.Receptionist, null, "hotelId", "Роль «Оператор рецепції» працює в одному готелі: оберіть готель замість області «вся мережа».")]
    [InlineData(RoleCodes.HotelManager, "00000000-0000-0000-0000-000000000001", "hotelId", "Готель не знайдено.")]
    [InlineData(RoleCodes.Guest, null, "role", "Оберіть роль персоналу.")]
    [InlineData("Director", null, "role", "Оберіть роль персоналу.")]
    public async Task RoleMustBeAStaffOneAndAHotelBoundRoleNeedsAnExistingHotel(string role, string? hotelId, string field, string message)
    {
        var email = $"staff.{TestData.Unique()}@zatyshok.ua";

        var problem = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Url, new { email, fullName = "Тестова Особа", role, hotelId = hotelId is null ? (Guid?)null : Guid.Parse(hotelId) }),
            HttpStatusCode.BadRequest);

        Assert.Equal([message], problem.Errors![field]);
        await using var db = api.CreateDbContext();
        Assert.False(await db.Users.AnyAsync(u => u.Email == email));
    }

    [Fact]
    public async Task NetworkRoleMayWorkInTheWholeNetworkOrInOneHotel()
    {
        var network = await CreateAsync(RoleCodes.Accountant, hotelId: null);
        var oneHotel = await CreateAsync(RoleCodes.ReservationAgent, Seed.Odesa);

        Assert.Equal((null, Seed.Odesa), (network.HotelId, oneHotel.HotelId));
    }

    [Fact]
    public async Task TakenEmailGetsConflictWhateverTheCase()
    {
        var problem = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Url, new { email = "Ivan.Petrenko@example.com", fullName = "Тестова Особа", role = RoleCodes.Accountant }),
            HttpStatusCode.Conflict);

        Assert.Equal("Обліковий запис з такою електронною поштою вже існує.", problem.Detail);
    }

    [Fact]
    public async Task UpdateChangesTheNameRoleAndHotelButNotTheOwnRole()
    {
        var account = await CreateAsync(RoleCodes.Housekeeper, Seed.Kyiv);

        var updated = await (await api.Client.PutJsonAsync($"{Url}/{account.Id}", new { fullName = "Нове Ім'я", role = RoleCodes.HeadHousekeeper, hotelId = Seed.Karpaty }))
            .ReadAsync<StaffAccountResponse>();
        var own = await Problem.ReadAsync(
            await api.Client.PutJsonAsync($"{Url}/{TestAuthentication.UserId}", new { fullName = "Шевчук Андрій Іванович", role = RoleCodes.Administrator }),
            HttpStatusCode.Conflict);
        var guest = await api.Client.PutJsonAsync($"{Url}/{DevelopmentDataSeeder.UserId(1)}", new { fullName = "Хтось", role = RoleCodes.Accountant });

        Assert.Equal(("Нове Ім'я", RoleCodes.HeadHousekeeper, Seed.Karpaty), (updated.FullName, updated.Role, updated.HotelId));
        Assert.Equal("Власні роль і готель змінює інший адміністратор.", own.Detail);
        Assert.Equal(HttpStatusCode.NotFound, guest.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(RoleCodes.ReservationAgent, (await db.Users.Include(u => u.Role).SingleAsync(u => u.Id == TestAuthentication.UserId)).Role.Code);
    }

    [Fact]
    public async Task BlockedAccountCannotSignInOrRenewItsSessionUntilUnblocked()
    {
        var (account, password) = await CreateWithOwnPasswordAsync();
        var session = await LoginAsync(account.Email, password);

        var blocked = await (await api.Client.PostAsync($"{Url}/{account.Id}/block", null)).ReadAsync<StaffAccountResponse>();
        var twice = await Problem.ReadAsync(await api.Client.PostAsync($"{Url}/{account.Id}/block", null), HttpStatusCode.Conflict);
        var self = await Problem.ReadAsync(await api.Client.PostAsync($"{Url}/{TestAuthentication.UserId}/block", null), HttpStatusCode.Conflict);

        Assert.Equal(UserStatus.Blocked, blocked.Status);
        Assert.Equal("Власний обліковий запис заблокувати не можна.", self.Detail);
        Assert.Equal("Обліковий запис: дію «заблокувати» заборонено в стані «заблокований».", twice.Detail);
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.RefreshToken }), HttpStatusCode.Unauthorized);
        var login = await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/login", new { email = account.Email, password }), HttpStatusCode.Unauthorized);
        Assert.Equal("Обліковий запис заблоковано. Зверніться до адміністратора мережі.", login.Detail);

        var unblocked = await (await api.Client.PostAsync($"{Url}/{account.Id}/unblock", null)).ReadAsync<StaffAccountResponse>();
        Assert.Equal(UserStatus.Active, unblocked.Status);
        await LoginAsync(account.Email, password);
    }

    [Fact]
    public async Task ResetSendsANewTemporaryPasswordEndsTheSessionsAndNamesTheAdministrator()
    {
        var (account, password) = await CreateWithOwnPasswordAsync();
        var session = await LoginAsync(account.Email, password);

        var reset = await (await api.Client.PostAsync($"{Url}/{account.Id}/reset-password", null)).ReadAsync<StaffAccountResponse>();

        Assert.True(reset.MustChangePassword);
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.RefreshToken }), HttpStatusCode.Unauthorized);
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/login", new { email = account.Email, password }), HttpStatusCode.Unauthorized);
        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages.Where(m => m.RelatedEntityId == account.Id).OrderByDescending(m => m.CreatedAtUtc).FirstAsync();
        Assert.Equal("Пароль скинуто – Затишок", letter.Subject);
        Assert.True((await LoginAsync(account.Email, TemporaryPasswordOf(letter.Body))).User.MustChangePassword);
        // The first change is the user's own, after the first login; the reset is the administrator's.
        var changes = await db.AuditLogs.Where(a => a.EntityId == account.Id && a.Action == AuditAction.PasswordChange).OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Equal([account.Id, TestAuthentication.UserId], changes.Select(a => a.UserId));
    }

    [Fact]
    public async Task ListShowsStaffOnlyAndFiltersByRoleHotelAndName()
    {
        var all = await (await api.Client.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<StaffAccountResponse>>();
        var kyivReception = await (await api.Client.GetAsync($"{Url}?role={RoleCodes.Receptionist}&hotelId={Seed.Kyiv}&search=МЕЛЬ"))
            .ReadAsync<PagedResponse<StaffAccountResponse>>();

        Assert.DoesNotContain(all.Items, u => u.Role == RoleCodes.Guest);
        Assert.Contains(all.Items, u => u.Email == "admin@zatyshok.ua");
        Assert.Equal("receptionist@zatyshok.ua", Assert.Single(kyivReception.Items).Email);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"{Url}/{DevelopmentDataSeeder.UserId(1)}")).StatusCode);
    }

    [Fact]
    public async Task RolesListTheStaffRolesNetworkOnesFirst()
    {
        var roles = await (await api.Client.GetAsync("/api/v1/roles")).ReadAsync<List<RoleResponse>>();

        Assert.Equal(8, roles.Count);
        Assert.DoesNotContain(roles, r => r.Code == RoleCodes.Guest);
        Assert.False(roles.First().IsHotelBound);
        Assert.True(roles.Last().IsHotelBound);
        Assert.Equal(4, roles.Count(r => r.IsHotelBound));
    }

    [Fact]
    public async Task OnlyTheAdministratorManagesAccounts()
    {
        var manager = await api.SignInAsync("manager@zatyshok.ua");
        var admin = await api.SignInAsync("admin@zatyshok.ua");

        await Problem.ReadAsync(await manager.GetAsync(Url), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await manager.GetAsync("/api/v1/roles"), HttpStatusCode.Forbidden);
        await (await admin.GetAsync(Url)).AssertStatusAsync(HttpStatusCode.OK);
    }

    private HttpClient Anonymous() => api.CreateAnonymousClient();

    private HttpClient Bearer(string accessToken)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<SessionResponse> LoginAsync(string email, string password)
        => await (await Anonymous().PostJsonAsync("/api/v1/auth/login", new { email, password })).ReadAsync<SessionResponse>();

    private async Task<StaffAccountResponse> CreateAsync(string role, Guid? hotelId)
        => await (await api.Client.PostJsonAsync(Url, new { email = $"staff.{TestData.Unique()}@zatyshok.ua", fullName = "Тестова Особа", role, hotelId }))
            .ReadAsync<StaffAccountResponse>(HttpStatusCode.Created);

    // An account that has replaced its temporary password, as after the first login.
    private async Task<(StaffAccountResponse Account, string Password)> CreateWithOwnPasswordAsync()
    {
        var account = await CreateAsync(RoleCodes.Accountant, hotelId: null);
        await using var db = api.CreateDbContext();
        var temporary = TemporaryPasswordOf((await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == account.Id)).Body);
        var session = await LoginAsync(account.Email, temporary);
        await (await Bearer(session.AccessToken).PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = temporary, newPassword = NewPassword }))
            .AssertStatusAsync(HttpStatusCode.OK);
        return (account, NewPassword);
    }

    private static string TemporaryPasswordOf(string body) => TemporaryPassword().Match(body).Groups[1].Value;

    [GeneratedRegex(@"Тимчасовий пароль: (\S+)")]
    private static partial Regex TemporaryPassword();
}
