using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeTemplatesTests
{
    [Fact]
    public async Task AddTemplate_WithInvalidContent_FailsAndStoresNothing()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var (result, template) = type.AddTemplate(NotificationChannel.Email, "default", "en", "Subject", "  ", true);

        Assert.True(result.IsFailure);
        Assert.Null(template);
        Assert.Empty(type.Templates);
        Assert.Equal(0, type.PublishedVersion);
    }

    [Fact]
    public async Task UpdateTemplate_ChangesSubjectAndBody()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var template = type.Templates.Single();

        var result = type.UpdateTemplate(template.Id, "New subject", "New body", isDefault: false);

        Assert.True(result.IsSuccess);
        Assert.Equal("New subject", template.Subject);
        Assert.Equal("New body", template.Body);
        Assert.True(template.IsDefault);
        Assert.NotNull(type.UpdatedAt);
    }

    [Fact]
    public async Task UpdateTemplate_MarkedAsDefault_TakesTheDefaultFromTheOtherVariant()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var original = type.Templates.Single();
        var (_, seasonal) = type.AddTemplate(NotificationChannel.Email, "christmas", "en", "Merry", "Ho ho", false);

        var result = type.UpdateTemplate(seasonal!.Id, "Merry", "Ho ho", isDefault: true);

        Assert.True(result.IsSuccess);
        Assert.True(seasonal.IsDefault);
        Assert.False(original.IsDefault);
    }

    [Fact]
    public async Task UpdateTemplate_Unknown_FailsWithTemplateNotFound()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.UpdateTemplate(NotificationTemplateId.New(), "Subject", "Body", false);

        Assert.True(result.IsFailure);
        Assert.Equal(CommunicationsErrorCodes.TemplateNotFound, Assert.Single(result.Errors).Error);
    }

    [Fact]
    public async Task UpdateTemplate_WithAnEmptyBody_FailsAndKeepsTheContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var template = type.Templates.Single();

        var result = type.UpdateTemplate(template.Id, "Changed", " ", false);

        Assert.True(result.IsFailure);
        Assert.Equal("Over budget", template.Subject);
        Assert.Equal("Hello {{user.firstName}}", template.Body);
    }

    [Fact]
    public async Task RemoveTemplate_OfTheDefault_PromotesTheDefaultVariantOfTheSameChannelAndLanguage()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();
        var (_, seasonal) = type.AddTemplate(NotificationChannel.Email, "christmas", "en", "Merry", "Ho ho", false);
        var (_, plain) = type.AddTemplate(NotificationChannel.Email, "default", "en", "Plain", "Body", false);
        var (_, other) = type.AddTemplate(NotificationChannel.Email, "easter", "en", "Egg", "Body", false);
        _ = type.UpdateTemplate(other!.Id, "Egg", "Body", isDefault: true);

        var result = type.RemoveTemplate(other.Id);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(type.Templates, t => t.Id == other.Id);
        Assert.True(plain!.IsDefault);
        Assert.False(seasonal!.IsDefault);
    }

    [Fact]
    public async Task RemoveTemplate_Unknown_FailsWithTemplateNotFound()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.RemoveTemplate(NotificationTemplateId.New());

        Assert.True(result.IsFailure);
        Assert.Equal(CommunicationsErrorCodes.TemplateNotFound, Assert.Single(result.Errors).Error);
        Assert.Single(type.Templates);
    }

    [Fact]
    public async Task RemoveTemplate_OfANonDefaultVariant_KeepsTheDefault()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var (_, seasonal) = type.AddTemplate(NotificationChannel.Email, "christmas", "en", "Merry", "Ho ho", false);

        var result = type.RemoveTemplate(seasonal!.Id);

        Assert.True(result.IsSuccess);
        Assert.True(type.Templates.Single().IsDefault);
    }
}
