namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>
/// One form of the contacts of a profile, so that the search finds a guest however the operator typed the
/// phone (FR-24, UC-09 A1): «+380 (67) 123-45-67» and «+380671234567» are the same number.
/// </summary>
public static class GuestContacts
{
    /// <summary>The phone without spaces, dashes and brackets, e.g. +380671234567.</summary>
    public static string NormalizePhone(string phone)
        => new(phone.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '(' or ')')).ToArray());

    /// <summary>The email without spaces around it and in lower case (addresses are compared ignoring case).</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
