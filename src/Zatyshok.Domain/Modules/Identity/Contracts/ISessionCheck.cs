namespace Zatyshok.Domain.Modules.Identity.Contracts;

/// <summary>
/// Public contract of the module «Ідентифікація та доступ» for the sign-in of a request (9.5): whether the session of
/// an access token still goes on. Logout, blocking and a password change or reset end the session, and its access
/// tokens stop working at once instead of at their expiry (FR-03, NFR-07).
/// </summary>
public interface ISessionCheck
{
    /// <summary>The session has a refresh token that is not revoked, and its absolute end has not come.</summary>
    Task<bool> IsActiveAsync(Guid sessionId, CancellationToken cancellationToken);
}
