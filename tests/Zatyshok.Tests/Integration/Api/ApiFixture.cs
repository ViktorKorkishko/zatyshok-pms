using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The API in a test host (WebApplicationFactory) on top of a temporary database of
/// <see cref="PostgresDatabaseFixture"/>: one database and one host per test class
/// (<c>IClassFixture&lt;ApiFixture&gt;</c>). Requests go through the whole ASP.NET Core pipeline
/// in memory, without a network port. The host runs in Development like <c>dotnet run</c>, so the
/// Development seed fills the database on start (README, «Демо-дані»): tests may read the seeded
/// rows (<see cref="Seed"/>), but each test changes only the rows it creates, because the tests of
/// a class share the database.
/// <para>
/// Requests of <see cref="Client"/> are signed in by a test scheme instead of a JWT: the user has every staff
/// role and the whole network, so a test of a resource does not depend on the role matrix. Tests of sign-in
/// and of the roles themselves use <see cref="CreateAnonymousClient"/> with real tokens of POST /api/v1/auth/login.
/// </para>
/// </summary>
public class ApiFixture : PostgresDatabaseFixture
{
    private WebApplicationFactory<Program>? _factory;

    /// <summary>Client of the host; created in <see cref="InitializeAsync"/>.</summary>
    public HttpClient Client { get; private set; } = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();

        _factory = new ZatyshokApiFactory(ConnectionString);

        // Creating the first client starts the host: Program runs and seeds the database.
        Client = SignIn(_factory.CreateClient(), hotelId: null);
    }

    /// <summary>A client without a user: only public endpoints answer, the others give 401.</summary>
    public HttpClient CreateAnonymousClient() => _factory!.CreateClient();

    /// <summary>A client with the real access token of the account (POST /api/v1/auth/login).</summary>
    public async Task<HttpClient> SignInAsync(string email, string password = DevelopmentDataSeeder.DemoPassword)
    {
        var client = CreateAnonymousClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        await login.AssertStatusAsync(System.Net.HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>
    /// A client of another host on the same database, with some services replaced, e.g. the hotel
    /// scope of a user of one hotel. The host is disposed together with this fixture.
    /// </summary>
    public HttpClient CreateClient(Action<IServiceCollection> replaceServices)
        => SignIn(
            _factory!.WithWebHostBuilder(builder => builder.ConfigureTestServices(replaceServices)).CreateClient(),
            hotelId: null);

    /// <summary>A client of a user of one hotel: the requests get that hotel scope (FR-02, 9.6).</summary>
    public HttpClient CreateClientForHotel(Guid hotelId) => SignIn(_factory!.CreateClient(), hotelId);

    private static HttpClient SignIn(HttpClient client, Guid? hotelId)
    {
        client.DefaultRequestHeaders.Add(TestAuthentication.RolesHeader, string.Join(",", TestAuthentication.StaffRoles));
        if (hotelId is { } id)
        {
            client.DefaultRequestHeaders.Add(TestAuthentication.HotelHeader, id.ToString());
        }

        return client;
    }

    public override async Task DisposeAsync()
    {
        // The host first: its pooled connections would keep the database open.
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await base.DisposeAsync();
    }

    private sealed class ZatyshokApiFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");

            // The SQL of every command and the warning that a test host has no HTTPS port would
            // fill the test output; the API's own records stay.
            builder.ConfigureLogging(logging => logging
                .AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning)
                .AddFilter("Microsoft.AspNetCore.HttpsPolicy", LogLevel.Error));

            // The context of Program reads ConnectionStrings:Default and DB_PASSWORD, and a
            // developer's user-secrets (README, step 4) would override a password set here through
            // configuration. Replacing the options after Program's registrations avoids both.
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<ZatyshokDbContext>>();
                services.AddDbContext<ZatyshokDbContext>((scope, options) => options
                    .UseZatyshokNpgsql(connectionString)
                    .AddDomainEventDispatcher(scope));

                // A request with the test headers is signed in by them, any other one by its JWT as in Program.
                services.AddAuthentication(options =>
                    {
                        options.DefaultScheme = TestAuthentication.SelectorScheme;
                        options.DefaultAuthenticateScheme = TestAuthentication.SelectorScheme;
                        options.DefaultChallengeScheme = TestAuthentication.SelectorScheme;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, _ => { })
                    .AddPolicyScheme(TestAuthentication.SelectorScheme, null, options => options.ForwardDefaultSelector = context =>
                        context.Request.Headers.ContainsKey(TestAuthentication.RolesHeader)
                            ? TestAuthentication.SchemeName
                            : JwtBearerDefaults.AuthenticationScheme);
            });
        }
    }
}

/// <summary>
/// Signs a test request in by its headers: the roles of <see cref="RolesHeader"/> and the hotel of
/// <see cref="HotelHeader"/>, for the seeded reservation agent, so that the author of a change exists.
/// </summary>
internal sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string SelectorScheme = "TestOrJwt";
    public const string RolesHeader = "X-Test-Roles";
    public const string HotelHeader = "X-Test-Hotel";

    /// <summary>The signed-in user of the test clients: the seeded reservation agent.</summary>
    public static readonly Guid UserId = Zatyshok.Infrastructure.Persistence.DevelopmentDataSeeder.UserId(3);

    public static readonly string[] StaffRoles =
    [
        RoleCodes.Receptionist, RoleCodes.ReservationAgent, RoleCodes.Housekeeper, RoleCodes.HeadHousekeeper,
        RoleCodes.HotelManager, RoleCodes.Accountant, RoleCodes.Executive, RoleCodes.Administrator,
    ];

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(RolesHeader, out var roles))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim>
        {
            new(ZatyshokClaims.UserId, UserId.ToString()),
            new(ZatyshokClaims.Name, "Тестовий Користувач"),
        };
        claims.AddRange(roles.ToString().Split(',').Select(role => new Claim(ZatyshokClaims.Role, role)));
        if (Request.Headers.TryGetValue(HotelHeader, out var hotel))
        {
            claims.Add(new Claim(ZatyshokClaims.HotelId, hotel.ToString()));
        }

        var identity = new ClaimsIdentity(claims, SchemeName, ZatyshokClaims.UserId, ZatyshokClaims.Role);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
