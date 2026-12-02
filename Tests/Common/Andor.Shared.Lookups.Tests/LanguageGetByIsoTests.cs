namespace Andor.Shared.Lookups.Tests;

public class LanguageGetByIsoTests
{
    [Theory]
    [InlineData("br")]
    [InlineData("BR")]
    public void GetByISO_WithKnownIso_ShouldReturnThatLanguage(string iso)
        => Assert.Equal(Language.Portuguese, Language.GetByISO(iso));

    [Fact]
    public void GetByISO_WithUnknownIso_ShouldFallBackToTheFirstLanguage()
        => Assert.Equal(Language.GetAll()[0], Language.GetByISO("xx"));
}
