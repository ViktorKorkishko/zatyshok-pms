using System.Security.Cryptography;
using System.Text;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>
/// Random tokens given to a user: refresh tokens (table 12.4) and the one-time tokens of email links (table 12.5).
/// The user gets the token, the database keeps only its SHA-256 hash, so a copy of the database does not let
/// anyone in. A slow hash is not needed here: the token has 256 random bits, unlike a password.
/// </summary>
public static class SecretTokens
{
    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
