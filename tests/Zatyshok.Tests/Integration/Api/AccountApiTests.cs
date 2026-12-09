using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zatyshok.Api.Modules.Identity;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Identity;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The own account of a user (FR-01): the registration of a guest with the confirmation of the email (UC-01), the
/// reset of a forgotten password (UC-03) and the change of the password, a temporary one included (UC-10). The
/// tests take the links from the letters in the outbox, as the user takes them from the mailbox.
/// </summary>
[Trait("Category", "Integration")]
public partial class AccountApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Password = "Тестовий-пароль-1";
    private const string NewPassword = "Новий-пароль-2027";
    private static readonly PasswordHasher Hasher = new();

    [Fact]
    public async Task RegistrationMakesAnUnconfirmedAccountWithAProfileAndALetterWithTheLink()
    {
        var email = $"Guest.{TestData.Unique()}@Example.com";

        var accepted = await (await RegisterAsync(email)).ReadAsync<RegistrationResponse>(HttpStatusCode.Accepted);

        Assert.Equal(email.ToLowerInvariant(), accepted.Email);
        Assert.InRange(accepted.ConfirmationLinkExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24));
        await using var db = api.CreateDbContext();
        var user = await db.Users.Include(u => u.Role).SingleAsync(u => u.Email == accepted.Email);
        Assert.Equal((UserStatus.PendingConfirmation, RoleCodes.Guest, null), (user.Status, user.Role.Code, user.FullName));

        // UC-01, postcondition: the profile is linked to the account, with the consent and the contacts in one form.
        var profile = await db.Guests.SingleAsync(g => g.UserId == user.Id);
        Assert.Equal(("Бондаренко", "Марія", "+380507654321", accepted.Email), (profile.LastName, profile.FirstName, profile.Phone, profile.Email));
        Assert.NotNull(profile.PersonalDataConsentAtUtc);

        // The letter has the token, the database only its hash (12.8.5).
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == user.Id);
        Assert.Equal(("EmailConfirmation", accepted.Email, "User", OutboxMessageStatus.Pending), (letter.Type, letter.Recipient, letter.RelatedEntityType, letter.Status));
        Assert.Contains("Доброго дня, Марія!", letter.Body);
        Assert.Contains("http://localhost:5173/confirm-email?token=", letter.Body);
        var token = TokenOf(letter);
        var stored = await db.AccountTokens.SingleAsync(t => t.UserId == user.Id);
        Assert.Equal((AccountTokenPurpose.EmailConfirmation, SecretTokens.Hash(token)), (stored.Purpose, stored.TokenHash));
        Assert.DoesNotContain(token, stored.TokenHash);
    }

    [Fact]
    public async Task ConfirmedGuestIsSignedInAndTheLinkWorksOnce()
    {
        var email = $"guest.{TestData.Unique()}@example.com";
        await (await RegisterAsync(email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var notYet = await Problem.ReadAsync(await Login(email, Password), HttpStatusCode.Unauthorized);
        var token = await LinkTokenAsync(email, "EmailConfirmation");

        var session = await (await Anonymous().PostJsonAsync("/api/v1/auth/confirm-email", new { token })).ReadAsync<SessionResponse>();
        var again = await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/confirm-email", new { token }), HttpStatusCode.BadRequest);

        Assert.Equal("Спершу підтвердьте електронну пошту за посиланням з листа.", notYet.Detail);
        Assert.Equal((RoleCodes.Guest, email, false), (session.User.Role, session.User.Email, session.User.IsStaff));
        Assert.StartsWith("Посилання для підтвердження недійсне", again.Errors!["token"].Single());
        await (await Login(email, Password)).AssertStatusAsync(HttpStatusCode.OK);
        await using var db = api.CreateDbContext();
        Assert.Equal(UserStatus.Active, (await db.Users.SingleAsync(u => u.Email == email)).Status);
    }

    [Fact]
    public async Task ConfirmationLinkExpiresAfter24Hours()
    {
        var email = $"guest.{TestData.Unique()}@example.com";
        await (await RegisterAsync(email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var token = await LinkTokenAsync(email, "EmailConfirmation");

        var problem = await Problem.ReadAsync(await Later(TimeSpan.FromHours(24.1)).PostJsonAsync("/api/v1/auth/confirm-email", new { token }), HttpStatusCode.BadRequest);

        Assert.Contains("token", problem.Errors!.Keys);
    }

    [Fact]
    public async Task RegisteredEmailGetsConflictWhateverTheCase()
    {
        var email = $"guest.{TestData.Unique()}@example.com";
        await (await RegisterAsync(email)).AssertStatusAsync(HttpStatusCode.Accepted);

        var twice = await Problem.ReadAsync(await RegisterAsync(email.ToUpperInvariant()), HttpStatusCode.Conflict);
        var staffEmail = await Problem.ReadAsync(await RegisterAsync("Receptionist@zatyshok.ua"), HttpStatusCode.Conflict);

        Assert.Equal(AccountService.EmailTaken, twice.Detail);
        Assert.Equal(AccountService.EmailTaken, staffEmail.Detail);
    }

    [Fact]
    public async Task RegistrationNeedsTheConsentALongEnoughPasswordAndAPhone()
    {
        var response = await Anonymous().PostJsonAsync("/api/v1/auth/register", new
        {
            email = "не-пошта",
            password = "1234567",
            lastName = "",
            firstName = "Марія",
            phone = "12-34",
            personalDataConsent = false,
        });

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(["Вкажіть коректну електронну пошту."], problem.Errors!["email"]);
        Assert.Equal(["Пароль має містити щонайменше 8 символів."], problem.Errors!["password"]);
        Assert.Equal(["Вкажіть прізвище."], problem.Errors!["lastName"]);
        Assert.Equal(["Телефон — від 7 до 15 цифр, можна з «+» на початку, наприклад +380671234567."], problem.Errors!["phone"]);
        Assert.Equal(["Без згоди на обробку персональних даних реєстрація неможлива."], problem.Errors!["personalDataConsent"]);
    }

    [Fact]
    public async Task ForgotPasswordAnswersTheSameForAnUnknownOrBlockedEmail()
    {
        var blocked = await CreateUserAsync(block: true);
        var unknown = $"nobody.{TestData.Unique()}@example.com";

        await (await ForgotAsync(unknown)).AssertStatusAsync(HttpStatusCode.Accepted);
        await (await ForgotAsync(blocked.Email)).AssertStatusAsync(HttpStatusCode.Accepted);

        await using var db = api.CreateDbContext();
        Assert.False(await db.OutboxMessages.AnyAsync(m => m.Recipient == unknown || m.Recipient == blocked.Email));
        Assert.False(await db.AccountTokens.AnyAsync(t => t.UserId == blocked.Id));
    }

    [Theory]
    [InlineData(RoleCodes.Guest, "http://localhost:5173/reset-password?token=")]
    [InlineData(RoleCodes.Accountant, "http://localhost:5174/reset-password?token=")]
    public async Task ResetLinkLeadsToTheClientOfTheUser(string role, string link)
    {
        var user = await CreateUserAsync(role);

        await (await ForgotAsync($" {user.Email.ToUpperInvariant()} ")).AssertStatusAsync(HttpStatusCode.Accepted);

        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == user.Id);
        Assert.Equal(("PasswordReset", user.Email, "Відновлення пароля – Затишок"), (letter.Type, letter.Recipient, letter.Subject));
        Assert.Contains(link, letter.Body);
        Assert.Contains("Посилання діє 1 годину", letter.Body);
    }

    [Fact]
    public async Task ResetSetsTheNewPasswordEndsEverySessionAndIsAudited()
    {
        var user = await CreateUserAsync();
        var session = await (await Login(user.Email, Password)).ReadAsync<SessionResponse>();
        await (await ForgotAsync(user.Email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var token = await LinkTokenAsync(user.Email, "PasswordReset");

        await (await ResetAsync(token, NewPassword)).AssertStatusAsync(HttpStatusCode.NoContent);
        var again = await Problem.ReadAsync(await ResetAsync(token, "Ще-один-пароль-1"), HttpStatusCode.BadRequest);

        Assert.StartsWith("Посилання для відновлення пароля недійсне", again.Errors!["token"].Single());
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.RefreshToken }), HttpStatusCode.Unauthorized);
        await Problem.ReadAsync(await Login(user.Email, Password), HttpStatusCode.Unauthorized);
        await (await Login(user.Email, NewPassword)).AssertStatusAsync(HttpStatusCode.OK);
        await using var db = api.CreateDbContext();
        var audit = await db.AuditLogs.SingleAsync(a => a.EntityId == user.Id && a.Action == AuditAction.PasswordChange);
        Assert.Equal((user.Id, "Тестова Особа"), (audit.UserId, audit.UserName));
    }

    [Fact]
    public async Task OnlyTheLastResetLinkWorksAndOnlyForAnHour()
    {
        var user = await CreateUserAsync();
        await (await ForgotAsync(user.Email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var first = await LinkTokenAsync(user.Email, "PasswordReset");
        await (await ForgotAsync(user.Email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var second = await LinkTokenAsync(user.Email, "PasswordReset");

        await Problem.ReadAsync(await ResetAsync(first, NewPassword), HttpStatusCode.BadRequest);
        await Problem.ReadAsync(await Later(TimeSpan.FromMinutes(61)).PostJsonAsync("/api/v1/auth/reset-password", new { token = second, newPassword = NewPassword }), HttpStatusCode.BadRequest);
        await (await ResetAsync(second, NewPassword)).AssertStatusAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task StaffPasswordNeedsTenCharactersAndAShortOneKeepsTheLink()
    {
        var user = await CreateUserAsync();
        await (await ForgotAsync(user.Email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var token = await LinkTokenAsync(user.Email, "PasswordReset");

        var problem = await Problem.ReadAsync(await ResetAsync(token, "123456789"), HttpStatusCode.BadRequest);

        Assert.Equal(["Пароль має містити щонайменше 10 символів."], problem.Errors!["newPassword"]);
        await (await ResetAsync(token, NewPassword)).AssertStatusAsync(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task ResetConfirmsTheEmailOfAnUnconfirmedGuest()
    {
        var email = $"guest.{TestData.Unique()}@example.com";
        await (await RegisterAsync(email)).AssertStatusAsync(HttpStatusCode.Accepted);
        var confirmation = await LinkTokenAsync(email, "EmailConfirmation");
        await (await ForgotAsync(email)).AssertStatusAsync(HttpStatusCode.Accepted);

        await (await ResetAsync(await LinkTokenAsync(email, "PasswordReset"), NewPassword)).AssertStatusAsync(HttpStatusCode.NoContent);

        await (await Login(email, NewPassword)).AssertStatusAsync(HttpStatusCode.OK);
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/confirm-email", new { token = confirmation }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TemporaryPasswordOpensOnlyItsChangeAndTheNewSessionOpensTheRest()
    {
        var user = await CreateUserAsync(RoleCodes.ReservationAgent, temporaryPassword: true);
        var temporary = await (await Login(user.Email, Password)).ReadAsync<SessionResponse>();
        var client = Bearer(temporary.AccessToken);

        var blocked = await Problem.ReadAsync(await client.GetAsync("/api/v1/guests"), HttpStatusCode.Forbidden);
        var changed = await (await client.PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = Password, newPassword = NewPassword }))
            .ReadAsync<SessionResponse>();

        Assert.True(temporary.User.MustChangePassword);
        Assert.Equal("Спершу змініть тимчасовий пароль.", blocked.Detail);
        Assert.False(changed.User.MustChangePassword);
        await (await Bearer(changed.AccessToken).GetAsync("/api/v1/guests")).AssertStatusAsync(HttpStatusCode.OK);
        await Problem.ReadAsync(await Anonymous().PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = temporary.RefreshToken }), HttpStatusCode.Unauthorized);
        await (await Anonymous().PostJsonAsync("/api/v1/auth/refresh", new { refreshToken = changed.RefreshToken })).ReadAsync<SessionResponse>();
        await using var db = api.CreateDbContext();
        Assert.False((await db.Users.SingleAsync(u => u.Id == user.Id)).MustChangePassword);
        Assert.Single(await db.AuditLogs.Where(a => a.EntityId == user.Id && a.Action == AuditAction.PasswordChange).ToListAsync());
    }

    [Fact]
    public async Task ChangeNeedsTheRightCurrentPasswordAndANewOne()
    {
        var user = await CreateUserAsync();
        var client = Bearer((await (await Login(user.Email, Password)).ReadAsync<SessionResponse>()).AccessToken);

        var wrong = await Problem.ReadAsync(
            await client.PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = "Інший-пароль-1", newPassword = NewPassword }),
            HttpStatusCode.BadRequest);
        var same = await Problem.ReadAsync(
            await client.PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = Password, newPassword = Password }),
            HttpStatusCode.BadRequest);
        var anonymous = await Anonymous().PostJsonAsync("/api/v1/auth/change-password", new { currentPassword = Password, newPassword = NewPassword });

        Assert.Equal(["Поточний пароль неправильний."], wrong.Errors!["currentPassword"]);
        Assert.Equal(["Новий пароль має відрізнятися від поточного."], same.Errors!["newPassword"]);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private HttpClient Anonymous() => api.CreateAnonymousClient();

    private HttpClient Bearer(string accessToken)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private HttpClient Later(TimeSpan shift) => api.CreateClient(services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(new ShiftedClock(shift));
    });

    private Task<HttpResponseMessage> RegisterAsync(string email) => Anonymous().PostJsonAsync("/api/v1/auth/register", new
    {
        email,
        password = Password,
        lastName = " Бондаренко ",
        firstName = "Марія",
        phone = "+380 (50) 765-43-21",
        personalDataConsent = true,
    });

    private Task<HttpResponseMessage> Login(string email, string password)
        => Anonymous().PostJsonAsync("/api/v1/auth/login", new { email, password });

    private Task<HttpResponseMessage> ForgotAsync(string email)
        => Anonymous().PostJsonAsync("/api/v1/auth/forgot-password", new { email });

    private Task<HttpResponseMessage> ResetAsync(string token, string newPassword)
        => Anonymous().PostJsonAsync("/api/v1/auth/reset-password", new { token, newPassword });

    // The token of the latest letter of the type, as the user takes it from the link.
    private async Task<string> LinkTokenAsync(string email, string type)
    {
        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages
            .Where(m => m.Recipient == email && m.Type == type)
            .OrderByDescending(m => m.CreatedAtUtc)
            .FirstAsync();
        return TokenOf(letter);
    }

    private static string TokenOf(OutboxMessage letter)
        => Uri.UnescapeDataString(TokenInLink().Match(letter.Body).Groups[1].Value);

    private async Task<User> CreateUserAsync(string roleCode = RoleCodes.Accountant, bool block = false, bool temporaryPassword = false)
    {
        await using var db = api.CreateDbContext();
        var roleId = await db.Roles.Where(r => r.Code == roleCode).Select(r => r.Id).SingleAsync();
        var email = $"user.{TestData.Unique()}@example.com";
        User user;
        if (roleCode == RoleCodes.Guest)
        {
            user = User.RegisterGuest(email, Hasher.Hash(Password), roleId, DateTime.UtcNow);
            user.ConfirmEmail();
        }
        else
        {
            user = User.CreateStaff(email, Hasher.Hash(Password), "Тестова Особа", roleId, hotelId: null, DateTime.UtcNow);
            user.MustChangePassword = temporaryPassword;
            if (block)
            {
                user.Block();
            }
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [GeneratedRegex(@"\?token=([A-Za-z0-9_\-%]+)")]
    private static partial Regex TokenInLink();

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + shift;
    }
}
