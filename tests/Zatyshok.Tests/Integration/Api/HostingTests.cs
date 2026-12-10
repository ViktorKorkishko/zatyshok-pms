using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Zatyshok.Api.Common.Hosting;
using Zatyshok.Infrastructure;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The API outside Development (README, «Запуск у контейнерах»): no Swagger and no demo data unless the configuration
/// turns them on, and HTTPS redirection only when no reverse proxy is configured.
/// </summary>
[Trait("Category", "Integration")]
public class ProductionHostTests(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task ProductionHostHasNoSwaggerAndLeavesTheDatabaseEmpty()
    {
        await using var host = new NonDevelopmentApiFactory(database.ConnectionString, new Dictionary<string, string?>());
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var swagger = await client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.NotFound, swagger.StatusCode);
        await using var db = database.CreateDbContext();
        Assert.Equal(0, await db.Hotels.CountAsync());
    }

    [Fact]
    public async Task WithoutAReverseProxyPlainHttpIsRedirectedToHttps()
    {
        await using var host = new NonDevelopmentApiFactory(database.ConnectionString, new Dictionary<string, string?>
        {
            ["https_port"] = "443",
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal("https://localhost/health", response.Headers.Location?.ToString());
    }

    [Fact]
    public void NetworkThatIsNotInCidrNotationStopsTheStart()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"{HostingSetup.KnownNetworksKey}:0"] = "172.16.0.0" })
            .Build();

        var error = Assert.Throws<InvalidOperationException>(() => HostingSetup.IsBehindReverseProxy(configuration));
        Assert.Contains("172.16.0.0", error.Message);
    }
}

/// <summary>The test environment of deploy/compose.yaml: behind nginx, with Swagger and the demo data.</summary>
[Trait("Category", "Integration")]
public class TestEnvironmentHostTests(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task TestEnvironmentServesSwaggerSeedsDemoDataAndLeavesHttpsToTheProxy()
    {
        await using var host = new NonDevelopmentApiFactory(database.ConnectionString, new Dictionary<string, string?>
        {
            [HostingSetup.SwaggerEnabledKey] = "true",
            [HostingSetup.SeedDemoDataKey] = "true",
            [$"{HostingSetup.KnownNetworksKey}:0"] = "172.16.0.0/12",
            ["https_port"] = "443",
        });
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var health = await client.GetAsync("/health");
        var swagger = await client.GetAsync("/swagger/v1/swagger.json");

        await health.AssertStatusAsync(HttpStatusCode.OK);
        await swagger.AssertStatusAsync(HttpStatusCode.OK);
        await using var db = database.CreateDbContext();
        Assert.Equal(5, await db.Hotels.CountAsync());
    }
}

/// <summary>The API in the Production environment on a test database, with the given configuration.</summary>
internal sealed class NonDevelopmentApiFactory(string connectionString, Dictionary<string, string?> settings)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");

        // Outside Development the signing key comes from the environment (README); here from the test.
        builder.UseSetting("Jwt:SigningKey", "test-only-signing-key-of-the-hosting-tests-0123456789");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning));

        // As in ApiFixture: the context reads the test database, not ConnectionStrings:Default.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<ZatyshokDbContext>>();
            services.AddDbContext<ZatyshokDbContext>((scope, options) => options
                .UseZatyshokNpgsql(connectionString)
                .AddSaveInterceptors(scope));
        });
    }
}
