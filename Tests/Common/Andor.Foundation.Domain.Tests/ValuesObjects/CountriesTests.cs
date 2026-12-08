using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Domain.Tests.ValuesObjects;

public class CountriesTests
{
    [Theory]
    [InlineData("pt", "PT")]
    [InlineData(" br ", "BR")]
    [InlineData("zz", "ZZ")]
    [InlineData("US", "ZZ")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_KeepsSupportedCodes_AndTurnsTheRestIntoOther(string? sent, string? expected)
        => Assert.Equal(expected, Countries.Normalize(sent));

    [Theory]
    [InlineData("BRL", "BR")]
    [InlineData("eur", "PT")]
    [InlineData("USD", "ZZ")]
    [InlineData(null, "ZZ")]
    public void FromCurrency_IsTheGuessWhenOnlyTheCurrencyIsKnown(string? currency, string expected)
        => Assert.Equal(expected, Countries.FromCurrency(currency));

    [Theory]
    [InlineData("PT", "EUR")]
    [InlineData("ZZ", "USD")]
    [InlineData("BR", "BRL")]
    [InlineData(null, "BRL")]
    public void CurrencyOf_IsTheCurrencyAFirstAccountStartsWith(string? country, string expected)
        => Assert.Equal(expected, Countries.CurrencyOf(country));
}
