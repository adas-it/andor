using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

/// <summary>Template selection: requested variant, then seasonal selection rules, then the default.</summary>
public class NotificationTypeResolveTemplateTests
{
    private static readonly DateTime Halloween = new(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NewYear = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Summer = new(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<NotificationType> CreateWelcomeAsync()
    {
        var type = await NotificationTypeFixture.CreateValidAsync(NotificationChannel.Email, NotificationChannel.InApp);
        type.AddTemplate(NotificationChannel.Email, "default", "en", "Welcome", "Hello", true);
        type.AddTemplate(NotificationChannel.Email, "halloween", "en", "Spooky welcome", "Boo", false);
        type.AddTemplate(NotificationChannel.Email, "new_year", "en", "Happy new year", "Cheers", false);
        type.AddTemplate(NotificationChannel.InApp, "default", "en", "Welcome", "Hello in app", true);
        return type;
    }

    [Fact]
    public async Task WithoutRules_UsesDefault()
    {
        var type = await CreateWelcomeAsync();

        var resolution = type.ResolveTemplate(NotificationChannel.Email, "en", null, Halloween);

        Assert.Equal("default", resolution!.Template.Variant);
        Assert.Equal(TemplateResolutionSource.Default, resolution.Source);
    }

    [Fact]
    public async Task ActiveSeasonalRule_SelectsItsVariant_OnlyInsideTheWindow()
    {
        var type = await CreateWelcomeAsync();
        type.AddSelectionRule("Halloween", "halloween", null, 10, 25, 11, 1, priority: 10, enabled: true);

        var inside = type.ResolveTemplate(NotificationChannel.Email, "en", null, Halloween);
        var outside = type.ResolveTemplate(NotificationChannel.Email, "en", null, Summer);

        Assert.Equal("halloween", inside!.Template.Variant);
        Assert.Equal(TemplateResolutionSource.SelectionRule, inside.Source);
        Assert.Equal("default", outside!.Template.Variant);
    }

    [Fact]
    public async Task RuleWindowCanWrapAroundTheYearEnd()
    {
        var type = await CreateWelcomeAsync();
        type.AddSelectionRule("New year", "new_year", NotificationChannel.Email, 12, 28, 1, 3, 1, true);

        Assert.Equal("new_year", type.ResolveTemplate(NotificationChannel.Email, "en", null, NewYear)!.Template.Variant);
        Assert.Equal("default", type.ResolveTemplate(NotificationChannel.Email, "en", null, Summer)!.Template.Variant);
    }

    [Fact]
    public async Task HighestPriorityRuleWins_AndDisabledRulesAreIgnored()
    {
        var type = await CreateWelcomeAsync();
        type.AddSelectionRule("Disabled", "new_year", null, 1, 1, 12, 31, 100, enabled: false);
        type.AddSelectionRule("Low", "new_year", null, 10, 1, 11, 30, 1, true);
        type.AddSelectionRule("High", "halloween", null, 10, 1, 11, 30, 5, true);

        var resolution = type.ResolveTemplate(NotificationChannel.Email, "en", null, Halloween);

        Assert.Equal("halloween", resolution!.Template.Variant);
        Assert.Equal("High", resolution.Rule!.Name);
    }

    [Fact]
    public async Task ChannelScopedRule_DoesNotAffectOtherChannels_AndMissingVariantFallsBackToDefault()
    {
        var type = await CreateWelcomeAsync();
        type.AddSelectionRule("Halloween email", "halloween", NotificationChannel.Email, 10, 25, 11, 1, 1, true);

        var inApp = type.ResolveTemplate(NotificationChannel.InApp, "en", null, Halloween);

        Assert.Equal("default", inApp!.Template.Variant);
        Assert.Equal("Hello in app", inApp.Template.Body);
    }

    [Fact]
    public async Task RequestedVariant_WinsOverRules_ButUnknownVariantIsOnlyAHint()
    {
        var type = await CreateWelcomeAsync();
        type.AddSelectionRule("Halloween", "halloween", null, 10, 25, 11, 1, 1, true);

        var forced = type.ResolveTemplate(NotificationChannel.Email, "en", "new_year", Halloween);
        var legacyTitle = type.ResolveTemplate(NotificationChannel.Email, "en", "wellcome", Summer);

        Assert.Equal("new_year", forced!.Template.Variant);
        Assert.Equal(TemplateResolutionSource.RequestedVariant, forced.Source);
        Assert.Equal("default", legacyTitle!.Template.Variant);
    }

    [Fact]
    public async Task NoTemplateForChannelOrLanguage_ReturnsNull()
    {
        var type = await CreateWelcomeAsync();

        Assert.Null(type.ResolveTemplate(NotificationChannel.Push, "en", null, Summer));
        Assert.Null(type.ResolveTemplate(NotificationChannel.Email, "pt-BR", null, Summer));
    }

    [Fact]
    public async Task RemovingTheDefault_PromotesAnotherTemplateOfThatChannel()
    {
        var type = await CreateWelcomeAsync();
        var defaultEmail = type.Templates.Single(t => t.Channel == NotificationChannel.Email && t.IsDefault);

        type.RemoveTemplate(defaultEmail.Id);

        Assert.Single(type.Templates, t => t.Channel == NotificationChannel.Email && t.IsDefault);
        Assert.NotNull(type.ResolveTemplate(NotificationChannel.Email, "en", null, Summer));
    }

    [Theory]
    [InlineData(2, 30)]
    [InlineData(13, 1)]
    [InlineData(0, 10)]
    public async Task SelectionRuleWithInvalidDate_IsRejected(int month, int day)
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var (result, rule) = type.AddSelectionRule("Bad", "halloween", null, month, day, 11, 1, 1, true);

        Assert.True(result.IsFailure);
        Assert.Null(rule);
        Assert.Empty(type.SelectionRules);
    }
}
