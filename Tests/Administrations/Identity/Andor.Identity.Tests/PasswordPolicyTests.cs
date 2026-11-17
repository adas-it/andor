using Andor.Identity.Application;
using Andor.Identity.Domain;

namespace Andor.Identity.Tests;

public class PasswordPolicyTests
{
    private static readonly PasswordPolicyOptions Policy = new() { MinimumLength = 10, RequireStrongPassword = true };

    [Theory]
    [InlineData(null, AccountErrors.PasswordRequired)]
    [InlineData("", AccountErrors.PasswordRequired)]
    [InlineData("Ab1!", AccountErrors.PasswordTooShort)]
    [InlineData("alllowercase-1", AccountErrors.PasswordNotStrong)]
    [InlineData("NoDigitsHere!", AccountErrors.PasswordNotStrong)]
    public void Rejects_weak_passwords(string? password, string expected)
        => PasswordPolicy.Validate(password, Policy).Should().Contain(expected);

    [Fact]
    public void Accepts_strong_password()
        => PasswordPolicy.Validate(AccountFixture.StrongPassword, Policy).Should().BeEmpty();

    [Fact]
    public void Rejects_lone_surrogates()
        => PasswordPolicy.Validate("Abcdefgh1!\uD800", Policy).Should().Equal(AccountErrors.PasswordRequired);
}
