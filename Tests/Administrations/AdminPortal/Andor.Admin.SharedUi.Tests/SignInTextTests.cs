using System.Globalization;
using Andor.Admin.SharedUi.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class SignInTextTests
{
    private static SignInText CreateWithRealResources()
    {
        var provider = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        return new SignInText(provider.GetRequiredService<IStringLocalizer<SignInResources>>());
    }

    [Fact]
    public void Language_StartsAsEnglish()
    {
        var text = new SignInText(new Mock<IStringLocalizer<SignInResources>>().Object);

        text.Language.Should().Be("en");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pt-BR")]
    [InlineData("de")]
    public void SetLanguage_SupportedLanguage_StoresItAndRaisesChanged(string language)
    {
        var text = new SignInText(new Mock<IStringLocalizer<SignInResources>>().Object);
        var raised = 0;
        text.Changed += () => raised++;

        text.SetLanguage(language);

        text.Language.Should().Be(language);
        raised.Should().Be(1);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("")]
    [InlineData("EN")]
    public void SetLanguage_UnsupportedLanguage_ThrowsAndKeepsCurrentLanguage(string language)
    {
        var text = new SignInText(new Mock<IStringLocalizer<SignInResources>>().Object);
        var raised = 0;
        text.Changed += () => raised++;

        var act = () => text.SetLanguage(language);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("language");
        text.Language.Should().Be("en");
        raised.Should().Be(0);
    }

    [Fact]
    public void Indexer_UsesTheSelectedCultureAndRestoresTheCallerCulture()
    {
        var culturesSeen = new List<string>();
        var localizer = new Mock<IStringLocalizer<SignInResources>>();
        localizer.Setup(l => l[It.IsAny<string>(), It.IsAny<object[]>()])
            .Returns((string name, object[] _) =>
            {
                culturesSeen.Add($"{CultureInfo.CurrentUICulture.Name}/{CultureInfo.CurrentCulture.Name}");
                return new LocalizedString(name, name);
            });
        var text = new SignInText(localizer.Object);
        text.SetLanguage("de");
        var callerUi = CultureInfo.CurrentUICulture;
        var callerCulture = CultureInfo.CurrentCulture;

        _ = text["Common.Help"];

        culturesSeen.Should().Equal("de/de");
        CultureInfo.CurrentUICulture.Should().BeSameAs(callerUi);
        CultureInfo.CurrentCulture.Should().BeSameAs(callerCulture);
    }

    [Fact]
    public void Indexer_WhenTheLocalizerThrows_StillRestoresTheCallerCulture()
    {
        var localizer = new Mock<IStringLocalizer<SignInResources>>();
        localizer.Setup(l => l[It.IsAny<string>(), It.IsAny<object[]>()]).Throws<InvalidOperationException>();
        var text = new SignInText(localizer.Object);
        text.SetLanguage("pt-BR");
        var callerUi = CultureInfo.CurrentUICulture;

        var act = () => text["Common.Help"];

        act.Should().Throw<InvalidOperationException>();
        CultureInfo.CurrentUICulture.Should().BeSameAs(callerUi);
    }

    [Theory]
    [InlineData("en", "Help")]
    [InlineData("pt-BR", "Ajuda")]
    [InlineData("de", "Hilfe")]
    public void Indexer_WithTheRealResources_TranslatesPerLanguage(string language, string expected)
    {
        var text = CreateWithRealResources();
        text.SetLanguage(language);

        text["Common.Help"].Should().Be(expected);
    }

    [Fact]
    public void Indexer_WithArguments_FormatsThem()
    {
        var text = CreateWithRealResources();
        text.SetLanguage("pt-BR");

        text["Mfa.DigitLabel", 3].Should().Be("Dígito 3 de 6");
    }

    [Fact]
    public void Indexer_UnknownKey_ReturnsTheKey()
    {
        var text = CreateWithRealResources();

        text["No.Such.Key"].Should().Be("No.Such.Key");
    }
}
