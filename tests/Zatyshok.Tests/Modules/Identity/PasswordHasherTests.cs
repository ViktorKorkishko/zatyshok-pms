using System.Diagnostics;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Tests.Modules.Identity;

/// <summary>Argon2id hashes of NFR-07: the PHC format with the OWASP parameters, salts, rehashing and the length rules.</summary>
public class PasswordHasherTests
{
    private static readonly PasswordHasher Hasher = new();

    [Fact]
    public void HashKeepsTheOwaspParametersAndARandomSalt()
    {
        var first = Hasher.Hash("правильний пароль");
        var second = Hasher.Hash("правильний пароль");

        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", first);
        Assert.NotEqual(first, second);
        Assert.Equal(PasswordVerification.Success, Hasher.Verify(first, "правильний пароль"));
        Assert.Equal(PasswordVerification.Success, Hasher.Verify(second, "правильний пароль"));
    }

    [Theory]
    [InlineData("правильний парол")]
    [InlineData("Правильний пароль")]
    [InlineData("")]
    public void WrongPasswordFails(string password)
        => Assert.Equal(PasswordVerification.Failed, Hasher.Verify(Hasher.Hash("правильний пароль"), password));

    [Fact]
    public void HashWithWeakerParametersVerifiesAndAsksForARehash()
    {
        var salt = new byte[16];
        var weak = PasswordHasher.Format(4096, 1, 1, salt, PasswordHasher.Compute("пароль-123", salt, 4096, 1, 1, 32));

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, Hasher.Verify(weak, "пароль-123"));
        Assert.Equal(PasswordVerification.Failed, Hasher.Verify(weak, "пароль-124"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("$argon2i$v=19$m=19456,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("$argon2id$v=19$m=999999999,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$not base64!$AAAA")]
    public void MalformedHashFailsWithoutAnException(string stored)
        => Assert.Equal(PasswordVerification.Failed, Hasher.Verify(stored, "пароль"));

    [Fact]
    public void UnknownUserTakesAVerificationToo()
    {
        Hasher.VerifyWithoutUser("прогрів");
        var known = Hasher.Hash("пароль-123");

        var watch = Stopwatch.StartNew();
        Hasher.Verify(known, "пароль-124");
        var withUser = watch.Elapsed;
        watch.Restart();
        var result = Hasher.VerifyWithoutUser("пароль-124");
        var withoutUser = watch.Elapsed;

        Assert.Equal(PasswordVerification.Failed, result);
        Assert.True(withoutUser > withUser / 4, $"{withoutUser} without a user, {withUser} with one");
    }

    [Theory]
    [InlineData(true, 9, false)]
    [InlineData(true, 10, true)]
    [InlineData(false, 7, false)]
    [InlineData(false, 8, true)]
    [InlineData(false, 128, true)]
    [InlineData(false, 129, false)]
    public void PasswordLengthDependsOnTheKindOfAccount(bool isStaff, int length, bool fits)
        => Assert.Equal(fits, PasswordPolicy.Check(new string('ж', length), isStaff) is null);
}
