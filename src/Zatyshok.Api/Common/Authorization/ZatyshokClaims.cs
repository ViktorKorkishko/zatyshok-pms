namespace Zatyshok.Api.Common.Authorization;

/// <summary>Claims of the access token (FR-02): who the user is, the role and the hotel scope.</summary>
public static class ZatyshokClaims
{
    /// <summary>Id of the user (JWT «sub»).</summary>
    public const string UserId = "sub";

    /// <summary>Role code (identity.Roles.Code); one per user (FR-02).</summary>
    public const string Role = "role";

    /// <summary>The only hotel of a hotel-bound role; absent for the whole network.</summary>
    public const string HotelId = "hotel_id";

    /// <summary>Full name of a staff member, for the audit log (UC-10).</summary>
    public const string Name = "name";

    /// <summary>The session of the refresh tokens (table 12.4).</summary>
    public const string SessionId = "sid";

    /// <summary>"true" while the temporary password is not changed (UC-10): the token opens only the password change.</summary>
    public const string MustChangePassword = "pwd_change";
}
