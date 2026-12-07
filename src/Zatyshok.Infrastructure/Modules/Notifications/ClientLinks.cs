using Microsoft.Extensions.Configuration;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Addresses of the two clients (NFR-11), where the links of the account letters lead: the guest portal and the
/// staff workplace (section «ClientLinks» of the configuration). The client page takes the token from the link
/// and sends it to the API.
/// </summary>
internal sealed record ClientLinks(string GuestPortal, string StaffWorkplace)
{
    public const string Section = "ClientLinks";

    public static ClientLinks From(IConfiguration configuration) => new(Read(configuration, "GuestPortal"), Read(configuration, "StaffWorkplace"));

    /// <summary>A page of a client with the token of a letter, e.g. https://zatyshok.ua/confirm-email?token=….</summary>
    public string WithToken(bool isStaff, string page, string token)
        => $"{Page(isStaff, page)}?token={Uri.EscapeDataString(token)}";

    public string Page(bool isStaff, string page) => $"{(isStaff ? StaffWorkplace : GuestPortal)}/{page}";

    private static string Read(IConfiguration configuration, string key)
        => Uri.TryCreate(configuration[$"{Section}:{key}"], UriKind.Absolute, out var uri)
            ? uri.ToString().TrimEnd('/')
            : throw new InvalidOperationException(
                $"{Section}:{key} is not configured (appsettings.json): the address of the client for the links in letters.");
}
