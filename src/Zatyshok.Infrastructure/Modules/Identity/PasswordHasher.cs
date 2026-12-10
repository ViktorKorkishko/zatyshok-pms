using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>Result of <see cref="PasswordHasher.Verify"/>.</summary>
public enum PasswordVerification
{
    Failed,
    Success,

    /// <summary>The password is right, but its hash has weaker parameters than the current ones: hash it again.</summary>
    SuccessRehashNeeded,
}

/// <summary>
/// Password hashes by Argon2id with the OWASP minimum of NFR-07 and 9.5: 19 MiB of memory, 2 iterations,
/// parallelism 1, a random 16-byte salt and a 32-byte hash. The hash is kept in the PHC string format
/// <c>$argon2id$v=19$m=19456,t=2,p=1$salt$hash</c>, so the parameters are stored with it and can be raised
/// later: a hash with weaker parameters still verifies and is reported for rehashing.
/// </summary>
public sealed class PasswordHasher
{
    /// <summary>Memory in KiB: 19 MiB.</summary>
    public const int MemoryKib = 19 * 1024;

    public const int Iterations = 2;

    public const int Parallelism = 1;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    // A hash to verify against when there is no such user, so that the answer takes as long as for a real
    // user and does not tell which emails are registered (UC-02 A1, UC-03 step 2).
    private readonly Lazy<string> _dummyHash;

    public PasswordHasher()
    {
        _dummyHash = new Lazy<string>(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(SaltBytes))));
    }

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Compute(password, salt, MemoryKib, Iterations, Parallelism, HashBytes);
        return Format(MemoryKib, Iterations, Parallelism, salt, hash);
    }

    public PasswordVerification Verify(string storedHash, string password)
    {
        // Argon2 takes no empty password, and the validators never let one through.
        if (string.IsNullOrEmpty(password) || !TryParse(storedHash, out var stored))
        {
            return PasswordVerification.Failed;
        }

        var actual = Compute(password, stored.Salt, stored.MemoryKib, stored.Iterations, stored.Parallelism, stored.Hash.Length);
        if (!CryptographicOperations.FixedTimeEquals(actual, stored.Hash))
        {
            return PasswordVerification.Failed;
        }

        return stored.MemoryKib < MemoryKib || stored.Iterations < Iterations
            ? PasswordVerification.SuccessRehashNeeded
            : PasswordVerification.Success;
    }

    /// <summary>Spends the time of one verification for a login of an unknown email; always fails.</summary>
    public PasswordVerification VerifyWithoutUser(string password)
    {
        Verify(_dummyHash.Value, password);
        return PasswordVerification.Failed;
    }

    internal static string Format(int memoryKib, int iterations, int parallelism, byte[] salt, byte[] hash)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"$argon2id$v=19$m={memoryKib},t={iterations},p={parallelism}${ToBase64(salt)}${ToBase64(hash)}");

    internal static byte[] Compute(string password, byte[] salt, int memoryKib, int iterations, int parallelism, int length)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKib,
            Iterations = iterations,
            DegreeOfParallelism = parallelism,
        };
        return argon2.GetBytes(length);
    }

    // PHC strings use standard Base64 without padding.
    private static string ToBase64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private static byte[] FromBase64(string text)
        => Convert.FromBase64String(text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '='));

    private static bool TryParse(string storedHash, out StoredHash stored)
    {
        stored = default;
        var parts = storedHash.Split('$');
        if (parts.Length != 6 || parts[0].Length != 0 || parts[1] != "argon2id" || parts[2] != "v=19")
        {
            return false;
        }

        var parameters = parts[3].Split(',');
        if (parameters.Length != 3
            || !TryReadParameter(parameters[0], "m=", 8, 1024 * 1024, out var memory)
            || !TryReadParameter(parameters[1], "t=", 1, 16, out var iterations)
            || !TryReadParameter(parameters[2], "p=", 1, 16, out var parallelism))
        {
            return false;
        }

        try
        {
            var salt = FromBase64(parts[4]);
            var hash = FromBase64(parts[5]);
            if (salt.Length < 8 || hash.Length is < 16 or > 64)
            {
                return false;
            }

            stored = new StoredHash(memory, iterations, parallelism, salt, hash);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryReadParameter(string text, string name, int min, int max, out int value)
    {
        value = 0;
        return text.StartsWith(name, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(name.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= min && value <= max;
    }

    private readonly record struct StoredHash(int MemoryKib, int Iterations, int Parallelism, byte[] Salt, byte[] Hash);
}
