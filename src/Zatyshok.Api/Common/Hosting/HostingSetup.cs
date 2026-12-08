using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Zatyshok.Api.Common.Hosting;

/// <summary>
/// How the API runs outside a developer's machine (report 2, 10.5 and 10.6.2): behind nginx, which terminates
/// TLS, and, in the test environment, with Swagger and demo data that Development has anyway.
/// </summary>
public static class HostingSetup
{
    /// <summary>CIDR networks of the reverse proxies whose X-Forwarded-For and X-Forwarded-Proto are trusted.</summary>
    public const string KnownNetworksKey = "ReverseProxy:KnownNetworks";

    /// <summary>Swagger outside Development, e.g. in the test environment, where the guest functions have no client yet.</summary>
    public const string SwaggerEnabledKey = "Swagger:Enabled";

    /// <summary>Demo data in an empty database outside Development (the test environment of the acceptance).</summary>
    public const string SeedDemoDataKey = "DemoData:Seed";

    /// <summary>Whether the API runs behind a reverse proxy: at least one network is listed under <see cref="KnownNetworksKey"/>.</summary>
    public static bool IsBehindReverseProxy(IConfiguration configuration) => ReadKnownNetworks(configuration).Count > 0;

    /// <summary>Swagger is served in Development and wherever <see cref="SwaggerEnabledKey"/> is true.</summary>
    public static bool IsSwaggerEnabled(IConfiguration configuration, IHostEnvironment environment)
        => environment.IsDevelopment() || configuration.GetValue<bool>(SwaggerEnabledKey);

    /// <summary>An empty database gets the demo data in Development and wherever <see cref="SeedDemoDataKey"/> is true.</summary>
    public static bool SeedsDemoData(IConfiguration configuration, IHostEnvironment environment)
        => environment.IsDevelopment() || configuration.GetValue<bool>(SeedDemoDataKey);

    /// <summary>
    /// Takes the client's address and scheme from the headers of nginx, but only from the listed networks: a
    /// client that reaches the API directly cannot pretend to come over HTTPS or from another address.
    /// </summary>
    public static IServiceCollection AddReverseProxySupport(this IServiceCollection services, IConfiguration configuration)
    {
        var networks = ReadKnownNetworks(configuration);

        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            // The defaults trust only the loopback addresses; here exactly the configured networks.
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();
            foreach (var network in networks)
            {
                options.KnownNetworks.Add(network);
            }
        });
    }

    private static List<Microsoft.AspNetCore.HttpOverrides.IPNetwork> ReadKnownNetworks(IConfiguration configuration)
    {
        var values = configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? [];
        var networks = new List<Microsoft.AspNetCore.HttpOverrides.IPNetwork>();

        foreach (var value in values.Where(v => !string.IsNullOrWhiteSpace(v)))
        {
            var parts = value.Trim().Split('/');
            if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var prefix) || !int.TryParse(parts[1], out var length))
            {
                throw new InvalidOperationException($"{KnownNetworksKey}: «{value}» is not a network in CIDR notation, e.g. 10.10.0.0/24.");
            }

            networks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(prefix, length));
        }

        return networks;
    }
}
