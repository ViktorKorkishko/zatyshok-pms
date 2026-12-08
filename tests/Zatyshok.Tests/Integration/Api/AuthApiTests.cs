using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zatyshok.Api.Modules.Identity;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Identity;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/auth (FR-01, UC-02, NFR-07): sign-in of every role, the lockout after 5 failures, the rotation of
/// refresh tokens with the end of a session whose old token comes again, logout, the idle end of a staff session,
/// the access token that stops working with its session and the audit of logins (FR-04). Tests that fail logins use
/// accounts of their own.
/// </summary>
[Trait("Category", "Integration")]
public class AuthApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Password = "Тестовий-пароль-1";
    private static readonly PasswordHasher Hasher = new();

    [Theory]
    [InlineData("ivan.petrenko@example.com", RoleCodes.Guest, false)]
    [InlineData("receptionist@zatyshok.ua", RoleCodes.Receptionist, true)]
    [InlineData("reservations@zatyshok.ua", RoleCodes.ReservationAgent, false)]
    [InlineData("housekeeper@zatyshok.ua", RoleCodes.Housekeeper, true)]
    [InlineData("head.housekeeper@zatyshok.ua", RoleCodes.HeadHousekeeper, true)]
    [InlineData("MANAGER@zatyshok.ua", RoleCodes.HotelManager, true)]
    [InlineData("accountant@zatyshok.ua", RoleCodes.Accountant, false)]
    [InlineData("executive@zatyshok.ua", RoleCodes.Executive, false)]
    [InlineData(" admin@zatyshok.ua ", RoleCodes.Administrator, false)]
    public async Task EveryDemoAccountSignsInWithItsRoleAndScope(string email, string role, bool hotelBound)
    {
        var session = await LoginAsync(email, DevelopmentDataSeeder.DemoPassword);

        Assert.Equal((role, role != RoleCodes.Guest, false), (session.User.Role, session.User.IsStaff, session.User.MustChangePassword));
        Assert.Equal(hotelBound ? Seed.Kyiv : null, session.User.HotelId);

        var claims = Payload(session.AccessToken);
        Assert.Equal(session.User.Id.ToString(), claims.GetProperty("sub").GetString());
        Assert.Equal(role, claims.GetProperty("role").GetString());
        Assert.Equal(hotelBound, claims.TryGetProperty("hotel_id", out _));
        Assert.InRange(session.AccessTokenExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

        // NFR-07: a staff session lasts 30 minutes without requests, a guest one 30 days.
        var expected = role == RoleCodes.Guest ? TimeSpan.FromDays(30) : TimeSpan.FromMinutes(30);
        Assert.InRange(session.RefreshTokenExpiresAtUtc - DateTime.UtcNow, expected - TimeSpan.FromMinutes(1), expected);
    }

    [Fact]
    public async Task UnknownEmailAndWrongPasswordGetTheSameAnswer()
    {
        var user = await CreateUserAsync();

        var unknown = await FailedLoginAsync($"nobody.{TestData.Unique()}@example.com", Password);
        var wrong = await FailedLoginAsync(user.Email, "Інший-пароль-1");

        Assert.Equal(AuthService.WrongCredentials, unknown.Detail);
        Assert.Equal(AuthService.WrongCredentials, wrong.Detail);
        await using var db = api.CreateDbContext();
        var failed = await db.AuditLogs.SingleAsync(a => a.EntityId == user.Id);
        Assert.Equal((AuditAction.LoginFailed, null, "User"), (failed.Action, failed.UserId, failed.EntityType));
    }

    [Fact]
    public async Task FifthFailedLoginInARowLocksTheAccountFor15Minutes()
    {
        var user = await CreateUserAsync();

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            Assert.Equal(AuthService.WrongCredentials, (await FailedLoginAsync(user.Email, "Інший-пароль-1")).Detail);
        }

        var fifth = await FailedLoginAsync(user.Email, "Інший-пароль-1");
        var rightPasswordTooLate = await FailedLoginAsync(user.Email, Password);

        Assert.Equal("Після 5 невдалих спроб вхід тимчасово заблоковано. Спробуйте через 15 хв.", fifth.Detail);
        Assert.StartsWith("Після 5 невдалих спроб вхід тимчасово заблоковано.", rightPasswordTooLate.Detail);
        await using var db = api.CreateDbContext();
        var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.InRange(saved.LockoutEndUtc!.Value - DateTime.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
        Assert.Equal(UserStatus.Active, saved.Status);
        var actions = await db.AuditLogs.Where(a => a.EntityId == user.Id).Select(a => a.Action).ToListAsync();
        Assert.Equal(6, actions.Count(a => a == AuditAction.LoginFailed));
        Assert.Single(actions, AuditAction.Lockout);
    }

    [Fact]
    public async Task SuccessfulLoginResetsTheFailuresAndIsAudited()
    {
        var user = await CreateUserAsync();
        await FailedLoginAsync(user.Email, "Інший-пароль-1");

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent(new { email = user.Email, password = Password }),
            Headers = { { "X-Correlation-Id", "login-test-1" } },
        };
        var session = await (await api.Client.SendAsync(request)).ReadAsync<SessionResponse>();

        Assert.Equal(user.Id, session.User.Id);
        await using var db = api.CreateDbContext();
        var saved = await db.Users.SingleAsync(u => u.Id == user.Id);
        Assert.Equal(0, saved.FailedLoginCount);
        Assert.NotNull(saved.LastLoginAtUtc);
        var login = await db.AuditLogs.SingleAsync(a => a.EntityId == user.Id && a.Action == AuditAction.Login);
        Assert.Equal((user.Id, "Тестова Особа", "login-test-1"), (login.UserId, login.UserName, login.CorrelationId));
    }

    [Fact]
    public async Task RefreshGivesANewPairAndAReusedTokenEndsTheSession()
    {
        var user = await CreateUserAsync();
        var first = await LoginAsync(user.Email, Password);

        var second = await RefreshAsync(first.RefreshToken);
        var third = await RefreshAsync(second.RefreshToken);

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Equal(first.User.Id, third.User.Id);
        Assert.Equal(Payload(first.AccessToken).GetProperty("sid").GetString(), Payload(third.AccessToken).GetProperty("sid").GetString());

        // The first token was exchanged already: whoever sends it again ends the session, the last token included.
        Assert.Equal(AuthService.SessionEnded, (await FailedRefreshAsync(first.RefreshToken)).Detail);
        await FailedRefreshAsync(third.RefreshToken);
    }

    [Fact]
    public async Task LogoutEndsTheSessionAndMayBeRepeated()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user.Email, Password);
        var other = await LoginAsync(user.Email, Password);

        await (await api.Client.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = session.RefreshToken })).AssertStatusAsync(HttpStatusCode.NoContent);
        await (await api.Client.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = session.RefreshToken })).AssertStatusAsync(HttpStatusCode.NoContent);

        await FailedRefreshAsync(session.RefreshToken);
        await RefreshAsync(other.RefreshToken);
    }

    [Fact]
    public async Task AccessTokenStopsWorkingAtOnceWhenItsSessionEnds()
    {
        var user = await CreateUserAsync();
        var session = await LoginAsync(user.Email, Password);
        var other = await LoginAsync(user.Email, Password);
        var tab = WithAccessToken(session.AccessToken);
        await (await tab.GetAsync("/api/v1/invoices")).AssertStatusAsync(HttpStatusCode.OK);

        await (await api.Client.PostJsonAsync("/api/v1/auth/logout", new { refreshToken = session.RefreshToken })).AssertStatusAsync(HttpStatusCode.NoContent);

        await Problem.ReadAsync(await tab.GetAsync("/api/v1/invoices"), HttpStatusCode.Unauthorized);
        await (await WithAccessToken(other.AccessToken).GetAsync("/api/v1/invoices")).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BlockedEmployeeLosesTheOpenSessionAtOnce()
    {
        var user = await CreateUserAsync();
        var tab = WithAccessToken((await LoginAsync(user.Email, Password)).AccessToken);
        await (await tab.GetAsync("/api/v1/invoices")).AssertStatusAsync(HttpStatusCode.OK);

        await (await api.Client.PostAsync($"/api/v1/users/{user.Id}/block", null)).AssertStatusAsync(HttpStatusCode.OK);

        await Problem.ReadAsync(await tab.GetAsync("/api/v1/invoices"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task StaffSessionEndsAfter30MinutesWithoutRequestsButAGuestOneLasts()
    {
        var staff = await LoginAsync((await CreateUserAsync()).Email, Password);
        var guest = await LoginAsync((await CreateUserAsync(RoleCodes.Guest)).Email, Password);

        var later = api.CreateClient(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new ShiftedClock(TimeSpan.FromMinutes(31)));
        });

        await Problem.ReadAsync(await later.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = staff.RefreshToken }), HttpStatusCode.Unauthorized);
        await (await later.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = guest.RefreshToken })).ReadAsync<SessionResponse>();
    }

    [Fact]
    public async Task UnconfirmedGuestAndBlockedStaffAreToldWhyOnlyWithTheRightPassword()
    {
        var pending = await CreateUserAsync(RoleCodes.Guest, confirm: false);
        var blocked = await CreateUserAsync(block: true);

        Assert.Equal("Спершу підтвердьте електронну пошту за посиланням з листа.", (await FailedLoginAsync(pending.Email, Password)).Detail);
        Assert.Equal("Обліковий запис заблоковано. Зверніться до адміністратора мережі.", (await FailedLoginAsync(blocked.Email, Password)).Detail);
        Assert.Equal(AuthService.WrongCredentials, (await FailedLoginAsync(blocked.Email, "Інший-пароль-1")).Detail);
    }

    [Fact]
    public async Task HashWithWeakerParametersIsReplacedAtLogin()
    {
        var salt = new byte[16];
        var weak = PasswordHasher.Format(4096, 1, 1, salt, PasswordHasher.Compute(Password, salt, 4096, 1, 1, 32));
        var user = await CreateUserAsync(passwordHash: weak);

        await LoginAsync(user.Email, Password);

        await using var db = api.CreateDbContext();
        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", (await db.Users.SingleAsync(u => u.Id == user.Id)).PasswordHash);
    }

    [Fact]
    public async Task LoginWithoutValuesGivesValidationProblem()
    {
        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync("/api/v1/auth/login", new { }), HttpStatusCode.BadRequest);

        Assert.Equal(["Вкажіть електронну пошту."], problem.Errors!["email"]);
        Assert.Equal(["Вкажіть пароль."], problem.Errors!["password"]);
    }

    private async Task<SessionResponse> LoginAsync(string email, string password)
        => await (await api.Client.PostJsonAsync("/api/v1/auth/login", new { email, password })).ReadAsync<SessionResponse>();

    private async Task<Problem> FailedLoginAsync(string email, string password)
        => await Problem.ReadAsync(await api.Client.PostJsonAsync("/api/v1/auth/login", new { email, password }), HttpStatusCode.Unauthorized);

    private async Task<SessionResponse> RefreshAsync(string refreshToken)
        => await (await api.Client.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken })).ReadAsync<SessionResponse>();

    private async Task<Problem> FailedRefreshAsync(string refreshToken)
        => await Problem.ReadAsync(await api.Client.PostJsonAsync("/api/v1/auth/refresh", new { refreshToken }), HttpStatusCode.Unauthorized);

    private async Task<User> CreateUserAsync(string roleCode = RoleCodes.Accountant, bool confirm = true, bool block = false, string? passwordHash = null)
    {
        await using var db = api.CreateDbContext();
        var roleId = await db.Roles.Where(r => r.Code == roleCode).Select(r => r.Id).SingleAsync();
        var email = $"user.{TestData.Unique()}@example.com";
        var hash = passwordHash ?? Hasher.Hash(Password);
        User user;
        if (roleCode == RoleCodes.Guest)
        {
            user = User.RegisterGuest(email, hash, roleId, DateTime.UtcNow);
            if (confirm)
            {
                user.ConfirmEmail();
            }
        }
        else
        {
            user = User.CreateStaff(email, hash, "Тестова Особа", roleId, hotelId: null, DateTime.UtcNow);
            user.MustChangePassword = false;
            if (block)
            {
                user.Block();
            }
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private HttpClient WithAccessToken(string accessToken)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static JsonElement Payload(string jwt)
    {
        var part = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(part.PadRight(part.Length + ((4 - (part.Length % 4)) % 4), '=')));
        return JsonDocument.Parse(json).RootElement;
    }

    private static StringContent JsonContent(object body)
        => new(JsonSerializer.Serialize(body, ApiJson.Options), Encoding.UTF8, "application/json");

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + shift;
    }
}
