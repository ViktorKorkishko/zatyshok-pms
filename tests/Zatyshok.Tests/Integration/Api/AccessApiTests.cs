using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Zatyshok.Api.Modules.Identity;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Identity;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The role and scope checks of every request (FR-02, NFR-08, АР-07) with real access tokens: 401 without a valid
/// token on every endpoint that needs sign-in, 403 for a role outside the list of the endpoint, the hotel scope of a
/// hotel-bound role, and the token of a temporary password (UC-10).
/// </summary>
[Trait("Category", "Integration")]
public class AccessApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    // appsettings.Development.json: the tests run the API in Development.
    private const string DevelopmentKey = "development-only-signing-key-of-zatyshok-pms-0123456789";

    [Fact]
    public async Task EveryEndpointThatNeedsSignInGives401WithoutAToken()
    {
        var anonymous = api.CreateAnonymousClient();
        using var document = JsonDocument.Parse(await anonymous.GetStringAsync("/swagger/v1/swagger.json"));
        var checkedCount = 0;

        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(o => o.Value.TryGetProperty("security", out _)))
            {
                // Every path parameter is an id ({id}, {itemId}); an unfilled one would give 404 before sign-in is checked.
                var url = Regex.Replace(path.Name, @"\{[^}]+\}", _ => Guid.NewGuid().ToString());
                using var request = new HttpRequestMessage(new HttpMethod(operation.Name.ToUpperInvariant()), url);
                if (operation.Name is "post" or "put")
                {
                    request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                }

                var response = await anonymous.SendAsync(request);

                var problem = await Problem.ReadAsync(response, HttpStatusCode.Unauthorized);
                Assert.Equal("Потрібно увійти в систему", problem.Title);
                Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
                checkedCount++;
            }
        }

        Assert.True(checkedCount > 40, $"only {checkedCount} endpoints need sign-in");
    }

    [Theory]
    [InlineData("/api/v1/hotels")]
    [InlineData("/api/v1/room-categories")]
    [InlineData("/api/v1/availability?city=Львів&checkIn=2027-05-10&checkOut=2027-05-12&guests=2")]
    public async Task PublicEndpointsAnswerWithoutAToken(string url)
        => await (await api.CreateAnonymousClient().GetAsync(url)).AssertStatusAsync(HttpStatusCode.OK);

    [Fact]
    public async Task RoleOutsideTheListOfTheEndpointGets403()
    {
        var housekeeper = await ClientOfAsync("housekeeper@zatyshok.ua");
        var guest = await ClientOfAsync("ivan.petrenko@example.com");

        var problem = await Problem.ReadAsync(await housekeeper.GetAsync("/api/v1/bookings"), HttpStatusCode.Forbidden);
        Assert.Equal("Ваша роль не має доступу до цієї дії.", problem.Detail);
        await (await housekeeper.GetAsync($"/api/v1/rooms?hotelId={Seed.Kyiv}")).AssertStatusAsync(HttpStatusCode.OK);
        await Problem.ReadAsync(await guest.GetAsync("/api/v1/guests"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await guest.PostJsonAsync("/api/v1/hotels", new { }), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task HotelBoundUserSeesOnlyTheOwnHotelAndANetworkUserSeesAll()
    {
        var receptionist = await ClientOfAsync("receptionist@zatyshok.ua");
        var agent = await ClientOfAsync("reservations@zatyshok.ua");

        // A record of another hotel by its id: 404, so its existence is not revealed (9.6).
        await Problem.ReadAsync(await receptionist.GetAsync($"/api/v1/bookings/{Seed.ConfirmedLvivBooking}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await receptionist.GetAsync($"/api/v1/rooms/{Seed.LvivRoom101}"), HttpStatusCode.NotFound);

        // Another hotel named explicitly: 403.
        await Problem.ReadAsync(await receptionist.GetAsync($"/api/v1/bookings?hotelId={Seed.Lviv}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await receptionist.GetAsync($"/api/v1/rooms?hotelId={Seed.Lviv}"), HttpStatusCode.Forbidden);

        await (await receptionist.GetAsync($"/api/v1/rooms/{Seed.KyivRoom101}")).AssertStatusAsync(HttpStatusCode.OK);
        await (await agent.GetAsync($"/api/v1/bookings/{Seed.ConfirmedLvivBooking}")).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TokenOfAnotherKeyAnExpiredOneAGarbledOneAndOneWithoutASessionAreRejected()
    {
        // The tokens below carry the session of a real sign-in; a well-signed token of a made-up session is refused.
        var session = await LoginAsync("reservations@zatyshok.ua", DevelopmentDataSeeder.DemoPassword);
        var sessionId = new JsonWebTokenHandler().ReadJsonWebToken(session.AccessToken).GetClaim("sid").Value;
        var anotherKey = Token("another-signing-key-that-nobody-configured-0123456789", DateTime.UtcNow.AddMinutes(10), sessionId);
        var expired = Token(DevelopmentKey, DateTime.UtcNow.AddMinutes(-5), sessionId);
        var withoutSession = Token(DevelopmentKey, DateTime.UtcNow.AddMinutes(10), Guid.NewGuid().ToString());
        var valid = Token(DevelopmentKey, DateTime.UtcNow.AddMinutes(10), sessionId);

        foreach (var token in new[] { anotherKey, expired, "not.a.token", withoutSession })
        {
            await Problem.ReadAsync(await WithToken(token).GetAsync("/api/v1/bookings"), HttpStatusCode.Unauthorized);
        }

        await (await WithToken(valid).GetAsync("/api/v1/bookings")).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TemporaryPasswordOpensNothingElse()
    {
        await using (var db = api.CreateDbContext())
        {
            var roleId = await db.Roles.Where(r => r.Code == RoleCodes.ReservationAgent).Select(r => r.Id).SingleAsync();
            db.Users.Add(User.CreateStaff("new.agent@example.com", new PasswordHasher().Hash("Тимчасовий-1"), "Нова Особа", roleId, null, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }

        var session = await LoginAsync("new.agent@example.com", "Тимчасовий-1");
        var problem = await Problem.ReadAsync(await WithToken(session.AccessToken).GetAsync("/api/v1/bookings"), HttpStatusCode.Forbidden);

        Assert.True(session.User.MustChangePassword);
        Assert.Equal("Спершу змініть тимчасовий пароль.", problem.Detail);
    }

    private Task<HttpClient> ClientOfAsync(string email) => api.SignInAsync(email);

    private async Task<SessionResponse> LoginAsync(string email, string password)
        => await (await api.CreateAnonymousClient().PostJsonAsync("/api/v1/auth/login", new { email, password })).ReadAsync<SessionResponse>();

    private HttpClient WithToken(string token)
    {
        var client = api.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // A token of the reservation agent, as the API would issue it, but with the given key and end.
    private static string Token(string key, DateTime expires, string sessionId)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "zatyshok",
            Audience = "zatyshok",
            Subject = new ClaimsIdentity(
                [new Claim("sub", TestAuthentication.UserId.ToString()), new Claim("role", RoleCodes.ReservationAgent), new Claim("sid", sessionId)]),
            NotBefore = expires.AddMinutes(-20),
            IssuedAt = expires.AddMinutes(-20),
            Expires = expires,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
        });
}
