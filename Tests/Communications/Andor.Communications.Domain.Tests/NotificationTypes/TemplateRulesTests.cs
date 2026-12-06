using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

/// <summary>Content limits of a template and date/channel limits of a selection rule.</summary>
public class TemplateRulesTests
{
    [Fact]
    public void NewTemplate_WithAnUnsupportedChannel_Fails()
    {
        var (result, template) = NotificationTemplate.New(NotificationTypeId.New(), NotificationChannel.Undefined,
            "default", "en", "Subject", "Body", true);

        Assert.True(result.IsFailure);
        Assert.Null(template);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(NotificationTemplate.Channel));
    }

    [Fact]
    public void NewTemplate_WithTooLongSubjectOrPreview_Fails()
    {
        var (subjectResult, _) = NotificationTemplate.New(NotificationTypeId.New(), NotificationChannel.Email,
            "default", "en", new string('s', NotificationTemplate.SubjectMaxLength + 1), "Body", true);
        var (previewResult, _) = NotificationTemplate.New(NotificationTypeId.New(), NotificationChannel.Email,
            "default", "en", "Subject", "Body", true, new string('p', NotificationTemplate.PreviewTextMaxLength + 1));

        Assert.Contains(subjectResult.Errors, e => e.FieldName == nameof(NotificationTemplate.Subject));
        Assert.Contains(previewResult.Errors, e => e.FieldName == nameof(NotificationTemplate.PreviewText));
    }

    [Fact]
    public void NewTemplate_NormalizesVariantLanguageAndPreview()
    {
        var (result, template) = NotificationTemplate.New(NotificationTypeId.New(), NotificationChannel.Email,
            "  Christmas ", " pt ", "Subject", "Body", false, "  Preview ");

        Assert.True(result.IsSuccess);
        Assert.Equal("christmas", template!.Variant);
        Assert.Equal("pt", template.ContentLanguage);
        Assert.Equal("Preview", template.PreviewText);
        Assert.True(template.Matches(NotificationChannel.Email, "PT"));
        Assert.False(template.Matches(NotificationChannel.Push, "pt"));
    }

    [Fact]
    public async Task ChangingATemplateToTooLongContent_IsRejectedAndKeepsTheOldContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var template = type.Templates.Single();

        var result = type.UpdateTemplate(template.Id, new string('s', NotificationTemplate.SubjectMaxLength + 1), "Body", false);

        Assert.True(result.IsFailure);
        Assert.Equal("Over budget", template.Subject);
    }

    [Fact]
    public void NewRule_WithAnUnsupportedChannel_Fails()
    {
        var (result, rule) = TemplateSelectionRule.New(NotificationTypeId.New(), "Rule", "halloween",
            NotificationChannel.Undefined, 1, 1, 2, 1, 1, true);

        Assert.True(result.IsFailure);
        Assert.Null(rule);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(TemplateSelectionRule.Channel));
    }

    [Theory]
    [InlineData(0, 1, 2, 1, nameof(TemplateSelectionRule.StartDay))]
    [InlineData(4, 31, 5, 1, nameof(TemplateSelectionRule.StartDay))]
    [InlineData(1, 1, 13, 1, nameof(TemplateSelectionRule.EndDay))]
    [InlineData(1, 1, 2, 30, nameof(TemplateSelectionRule.EndDay))]
    public void NewRule_WithAnImpossibleDate_FailsOnTheRightField(int startMonth, int startDay, int endMonth, int endDay, string field)
    {
        var (result, _) = TemplateSelectionRule.New(NotificationTypeId.New(), "Rule", "halloween", null,
            startMonth, startDay, endMonth, endDay, 1, true);

        Assert.Contains(result.Errors, e => e.FieldName == field);
    }

    [Fact]
    public void NewRule_AcceptsTheLeapDay_AndAWindowWrappingTheYearEnd()
    {
        var (result, rule) = TemplateSelectionRule.New(NotificationTypeId.New(), "New year", "newyear", null,
            12, 20, 2, 29, 1, true);

        Assert.True(result.IsSuccess);
        Assert.True(rule!.AppliesTo(NotificationChannel.Email, new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)));
        Assert.True(rule.AppliesTo(NotificationChannel.Email, new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)));
        Assert.False(rule.AppliesTo(NotificationChannel.Email, new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Rule_Disabled_NeverApplies()
    {
        var (_, rule) = TemplateSelectionRule.New(NotificationTypeId.New(), "Always", "x1", null, 1, 1, 12, 31, 1, false);

        Assert.False(rule!.AppliesTo(NotificationChannel.Email, new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc)));
    }
}
