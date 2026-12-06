using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeSelectionRulesTests
{
    private static readonly DateTime Halloween = new(2026, 10, 30, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<(NotificationType Type, TemplateSelectionRule Rule)> WithRuleAsync()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.AddTemplate(NotificationChannel.Email, "halloween", "en", "Boo", "Spooky", false);
        var (result, rule) = type.AddSelectionRule("Halloween", "halloween", NotificationChannel.Email, 10, 25, 11, 1, 5, true);
        Assert.True(result.IsSuccess);
        return (type, rule!);
    }

    [Fact]
    public async Task AddSelectionRule_StoresTheRuleAndMakesTheSeasonalVariantWin()
    {
        var (type, rule) = await WithRuleAsync();

        var resolution = type.ResolveTemplate(NotificationChannel.Email, "en", null, Halloween);

        Assert.Equal(rule, Assert.Single(type.SelectionRules));
        Assert.Equal(TemplateResolutionSource.SelectionRule, resolution!.Source);
        Assert.Equal("halloween", resolution.Template.Variant);
    }

    [Fact]
    public async Task AddSelectionRule_WithAnInvalidDate_FailsAndStoresNothing()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var (result, rule) = type.AddSelectionRule("Broken", "halloween", null, 2, 30, 11, 1, 5, true);

        Assert.True(result.IsFailure);
        Assert.Null(rule);
        Assert.Empty(type.SelectionRules);
    }

    [Fact]
    public async Task UpdateSelectionRule_ChangesTheWindow()
    {
        var (type, rule) = await WithRuleAsync();

        var result = type.UpdateSelectionRule(rule.Id, "Late autumn", "halloween", null, 11, 2, 11, 30, 9, true);

        Assert.True(result.IsSuccess);
        Assert.Equal("Late autumn", rule.Name);
        Assert.Null(rule.Channel);
        Assert.False(rule.AppliesTo(NotificationChannel.Email, Halloween));
        Assert.True(rule.AppliesTo(NotificationChannel.Push, new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc)));
        Assert.NotNull(type.UpdatedAt);
    }

    [Fact]
    public async Task UpdateSelectionRule_WithAnInvalidDate_FailsAndKeepsTheRule()
    {
        var (type, rule) = await WithRuleAsync();

        var result = type.UpdateSelectionRule(rule.Id, "Halloween", "halloween", null, 13, 1, 11, 1, 5, true);

        Assert.True(result.IsFailure);
        Assert.Equal(10, rule.StartMonth);
        Assert.Equal(NotificationChannel.Email, rule.Channel);
    }

    [Fact]
    public async Task UpdateSelectionRule_Unknown_FailsWithSelectionRuleNotFound()
    {
        var (type, _) = await WithRuleAsync();

        var result = type.UpdateSelectionRule(TemplateSelectionRuleId.New(), "Rule", "halloween", null, 1, 1, 2, 1, 1, true);

        Assert.True(result.IsFailure);
        Assert.Equal(CommunicationsErrorCodes.SelectionRuleNotFound, Assert.Single(result.Errors).Error);
    }

    [Fact]
    public async Task RemoveSelectionRule_FallsBackToTheDefaultTemplate()
    {
        var (type, rule) = await WithRuleAsync();

        var result = type.RemoveSelectionRule(rule.Id);
        var resolution = type.ResolveTemplate(NotificationChannel.Email, "en", null, Halloween);

        Assert.True(result.IsSuccess);
        Assert.Empty(type.SelectionRules);
        Assert.Equal(TemplateResolutionSource.Default, resolution!.Source);
    }

    [Fact]
    public async Task RemoveSelectionRule_Unknown_FailsWithSelectionRuleNotFound()
    {
        var (type, _) = await WithRuleAsync();

        var result = type.RemoveSelectionRule(TemplateSelectionRuleId.New());

        Assert.True(result.IsFailure);
        Assert.Equal(CommunicationsErrorCodes.SelectionRuleNotFound, Assert.Single(result.Errors).Error);
        Assert.Single(type.SelectionRules);
    }
}
