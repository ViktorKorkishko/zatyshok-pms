using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Zatyshok.Api.Common.Authorization;

/// <summary>What an access token says about the user (FR-02).</summary>
public sealed record AccessTokenSubject(Guid UserId, string Role, Guid? HotelId, string? FullName, Guid SessionId, bool MustChangePassword);

/// <summary>
/// Issues the short-lived JWT access tokens (9.5, NFR-07) signed with HMAC-SHA256. The refresh tokens are not JWT:
/// they are random strings kept by the Identity module, so a session can be ended at once.
/// </summary>
public sealed class AccessTokens(IOptions<JwtSettings> settings, TimeProvider clock)
{
    /// <summary>
    /// Lifetime of an access token (NFR-07). A token of an ended session stops working at once (the session check of
    /// AuthenticationSetup); a new role or hotel reaches the token at its next refresh, at the latest after this time.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>The HMAC key of the settings, for signing and for validation.</summary>
    public static SymmetricSecurityKey Key(JwtSettings settings) => new(Encoding.UTF8.GetBytes(settings.SigningKey));

    /// <summary>A signed token for the subject, valid for <see cref="Lifetime"/> from now.</summary>
    public (string Token, DateTime ExpiresAtUtc) Issue(AccessTokenSubject subject)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now + Lifetime;
        var claims = new List<Claim>
        {
            new(ZatyshokClaims.UserId, subject.UserId.ToString()),
            new(ZatyshokClaims.Role, subject.Role),
            new(ZatyshokClaims.SessionId, subject.SessionId.ToString()),
        };
        if (subject.HotelId is { } hotelId)
        {
            claims.Add(new Claim(ZatyshokClaims.HotelId, hotelId.ToString()));
        }

        if (!string.IsNullOrEmpty(subject.FullName))
        {
            claims.Add(new Claim(ZatyshokClaims.Name, subject.FullName));
        }

        if (subject.MustChangePassword)
        {
            claims.Add(new Claim(ZatyshokClaims.MustChangePassword, "true"));
        }

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Value.Issuer,
            Audience = settings.Value.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(Key(settings.Value), SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}
