namespace Andor.Shared.Lookups.Tests;

public class LanguageGetByIdTests
{
    [Fact]
    public void GetById_WithKnownId_ShouldReturnThatLanguage()
        => Assert.Equal(Language.Spanish, Language.GetById(Language.Spanish.Id));

    [Fact]
    public void GetById_WithUnknownId_ShouldFallBackToTheFirstLanguage()
        => Assert.Equal(Language.GetAll()[0], Language.GetById(Guid.NewGuid()));
}
