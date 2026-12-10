using System.Security.Cryptography;
using System.Text;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>
/// Random tokens given to a user: refresh tokens (table 12.4), the one-time tokens of email links (table 12.5) and
/// temporary passwords (UC-10). The user gets the token, the database keeps only its SHA-256 hash, so a copy of the
/// database does not let anyone in. A slow hash is not needed here: the token has 256 random bits, unlike a
/// password. A temporary password is a password: it gets the Argon2id hash.
/// </summary>
public static class SecretTokens
{
    // Letters and digits that cannot be mistaken for each other when typed from a letter (no 0/O, 1/l/I).
    private const string PasswordCharacters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    /// <summary>Length of a temporary password: longer than the staff minimum, about 70 random bits.</summary>
    public const int TemporaryPasswordLength = 12;

    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>A temporary password for a staff member (UC-10), which the user replaces at the first login.</summary>
    public static string NewTemporaryPassword() => RandomNumberGenerator.GetString(PasswordCharacters, TemporaryPasswordLength);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
