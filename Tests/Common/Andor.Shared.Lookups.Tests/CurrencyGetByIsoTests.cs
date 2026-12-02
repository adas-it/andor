namespace Andor.Shared.Lookups.Tests;

public class CurrencyGetByIsoTests
{
    [Theory]
    [InlineData("BRL")]
    [InlineData("brl")]
    public void GetByISO_WithKnownIso_ShouldReturnThatCurrency(string iso)
        => Assert.Equal("BRL", Currency.GetByISO(iso).ISO);

    [Theory]
    [InlineData("XYZ")]
    [InlineData(null)]
    public void GetByISO_WithUnknownIso_ShouldFallBackToTheFirstCurrency(string? iso)
        => Assert.Equal(Currency.GetAll()[0].Id, Currency.GetByISO(iso).Id);
}
