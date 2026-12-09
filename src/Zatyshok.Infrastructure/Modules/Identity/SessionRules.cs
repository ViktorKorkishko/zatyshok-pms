namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>
/// Lifetimes of a session (NFR-07). A staff session ends after 30 minutes without requests or 12 hours after the
/// login, a guest session 30 days after the login. The short access token of the API (15 minutes) is renewed by
/// the refresh token, and each renewal moves the idle end forward.
/// </summary>
public static class SessionRules
{
    public static readonly TimeSpan StaffIdleTimeout = TimeSpan.FromMinutes(30);

    public static readonly TimeSpan StaffSessionLifetime = TimeSpan.FromHours(12);

    public static readonly TimeSpan GuestSessionLifetime = TimeSpan.FromDays(30);

    public static DateTime SessionEnd(bool isStaff, DateTime loginUtc)
        => loginUtc + (isStaff ? StaffSessionLifetime : GuestSessionLifetime);

    /// <summary>End of a refresh token issued now: the idle end of staff, but never after the end of the session.</summary>
    public static DateTime TokenEnd(bool isStaff, DateTime nowUtc, DateTime sessionEndUtc)
        => isStaff && nowUtc + StaffIdleTimeout < sessionEndUtc ? nowUtc + StaffIdleTimeout : sessionEndUtc;
}
