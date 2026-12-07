namespace Zatyshok.Domain.Modules.Identity;

/// <summary>
/// Length rules of passwords (NFR-07, UC-01 step 3). There are no composition rules (digits, symbols): OWASP
/// recommends length over composition. The upper bound keeps the cost of one Argon2id hash bounded.
/// </summary>
public static class PasswordPolicy
{
    /// <summary>Minimum for staff accounts (NFR-07).</summary>
    public const int StaffMinLength = 10;

    /// <summary>Minimum for guests: NFR-07 sets none, 8 is the OWASP minimum (assumption).</summary>
    public const int GuestMinLength = 8;

    public const int MaxLength = 128;

    public static int MinLength(bool isStaff) => isStaff ? StaffMinLength : GuestMinLength;

    /// <summary>A Ukrainian message about the length, or null when the password fits.</summary>
    public static string? Check(string? password, bool isStaff)
    {
        var min = MinLength(isStaff);
        if (string.IsNullOrEmpty(password) || password.Length < min)
        {
            return $"Пароль має містити щонайменше {min} символів.";
        }

        return password.Length > MaxLength ? $"Пароль не може бути довшим за {MaxLength} символів." : null;
    }
}
