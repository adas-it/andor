using System.Security.Cryptography;
using Andor.Foundation.Infrastructure.Encryption;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Andor.Foundation.Infrastructure.Tests;

/// <summary>The key is process-wide, so these tests do not run in parallel with each other.</summary>
[Collection("FieldEncryption")]
public sealed class FieldEncryptionTests : IDisposable
{
    private const string Column = "Accounts.FinancialMovement.Name";
    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public FieldEncryptionTests() => FieldEncryption.Configure(NewKey());

    public void Dispose() => FieldEncryption.Configure(null);

    [Fact]
    public void RoundTrips_AndTheStoredValueDoesNotShowTheText()
    {
        var stored = FieldEncryption.Protect("Escola dos filhos", Column)!;

        stored.Should().StartWith(FieldEncryption.Prefix).And.NotContain("Escola");
        FieldEncryption.Unprotect(stored, Column).Should().Be("Escola dos filhos");
    }

    [Fact]
    public void TheSameTextEncryptsDifferentlyEachTime()
        => FieldEncryption.Protect("MEO", Column).Should().NotBe(FieldEncryption.Protect("MEO", Column));

    [Fact]
    public void AValueCannotBeMovedToAnotherColumn()
    {
        var stored = FieldEncryption.Protect("MEO", Column)!;

        var act = () => FieldEncryption.Unprotect(stored, "Accounts.FinancialMovement.Description");

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void ATamperedValueIsRefused()
    {
        var stored = FieldEncryption.Protect("MEO", Column)!;
        var bytes = Convert.FromBase64String(stored[FieldEncryption.Prefix.Length..]);
        bytes[^1] ^= 1;

        var act = () => FieldEncryption.Unprotect(FieldEncryption.Prefix + Convert.ToBase64String(bytes), Column);

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void PlainTextAlreadyStoredStillReads_AndNullStaysNull()
    {
        FieldEncryption.Unprotect("MEO", Column).Should().Be("MEO");
        FieldEncryption.Protect(null, Column).Should().BeNull();
        FieldEncryption.Unprotect(null, Column).Should().BeNull();
    }

    [Fact]
    public void AValueIsNotEncryptedTwice()
    {
        var stored = FieldEncryption.Protect("MEO", Column)!;

        FieldEncryption.Protect(stored, Column).Should().Be(stored);
    }

    [Fact]
    public void WithoutAKey_NothingIsEncrypted_ButAnEncryptedValueFailsLoudly()
    {
        var stored = FieldEncryption.Protect("MEO", Column)!;
        FieldEncryption.Configure(null);

        FieldEncryption.Enabled.Should().BeFalse();
        FieldEncryption.Protect("MEO", Column).Should().Be("MEO");
        var act = () => FieldEncryption.Unprotect(stored, Column);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AnotherKeyCannotRead()
    {
        var stored = FieldEncryption.Protect("MEO", Column)!;
        FieldEncryption.Configure(NewKey());

        var act = () => FieldEncryption.Unprotect(stored, Column);

        act.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void AKeyOfTheWrongSizeIsRefused()
    {
        var act = () => FieldEncryption.Configure(Convert.ToBase64String(new byte[16]));

        act.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(120, 'a')]
    [InlineData(120, 'ã')]
    [InlineData(250, '€')]
    public void TheColumnLengthHoldsTheLongestValue(int chars, char c)
    {
        var stored = FieldEncryption.Protect(new string(c, chars), Column)!;

        stored.Length.Should().BeLessThanOrEqualTo(FieldEncryption.EncryptedLength(chars));
    }

    [Fact]
    public void TheEmojiOfTheNoticesSurvive()
        => FieldEncryption.Unprotect(FieldEncryption.Protect("🤖 ⏰ 日本語", Column), Column).Should().Be("🤖 ⏰ 日本語");

    [Fact]
    public async Task TheBackfillDoesNothingWithoutARelationalDatabase()
    {
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var context = new DbContext(options);

        (await EncryptionBackfill.RunAsync(context, [new("Accounts", "FinancialMovement", "Name")], CancellationToken.None)).Should().Be(0);
    }
}
