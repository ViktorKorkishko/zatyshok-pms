using System.ComponentModel.DataAnnotations;
using System.Text;

namespace Zatyshok.Api.Common.Authorization;

/// <summary>
/// Settings of the access tokens, section «Jwt» of the configuration. The signing key is a secret: in Development
/// it comes from appsettings.Development.json, elsewhere from user-secrets or the variable Jwt__SigningKey
/// (README). The application does not start without a key of at least 32 bytes (HMAC-SHA256).
/// </summary>
public sealed class JwtSettings : IValidatableObject
{
    /// <summary>Name of the configuration section.</summary>
    public const string Section = "Jwt";

    /// <summary>Shortest key for HMAC-SHA256: 256 bits.</summary>
    public const int MinKeyBytes = 32;

    /// <summary>Issuer («iss») of the tokens.</summary>
    public string Issuer { get; set; } = "zatyshok";

    /// <summary>Audience («aud») of the tokens.</summary>
    public string Audience { get; set; } = "zatyshok";

    /// <summary>Secret key of HMAC-SHA256, at least <see cref="MinKeyBytes"/> bytes.</summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Encoding.UTF8.GetByteCount(SigningKey) < MinKeyBytes)
        {
            yield return new ValidationResult(
                $"Jwt:SigningKey must be at least {MinKeyBytes} bytes: set it with user-secrets or the Jwt__SigningKey variable (README).",
                [nameof(SigningKey)]);
        }
    }
}
