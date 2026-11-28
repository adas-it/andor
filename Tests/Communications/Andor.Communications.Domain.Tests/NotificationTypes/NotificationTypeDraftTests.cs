using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeDraftTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task AddingTheFirstTemplate_MakesTheTypeLiveAtVersionOne()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        Assert.Equal(1, type.PublishedVersion);
        Assert.False(type.HasDraft);
    }

    [Fact]
    public async Task SaveDraft_KeepsPublishedTemplatesUntouched()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft("Budget limit reached",
            [NotificationTypeFixture.Entry(subject: "Changed subject")]), "Mei Chen", Now);

        Assert.True(result.IsSuccess);
        Assert.True(type.HasDraft);
        Assert.Equal("Over budget", type.Templates.Single().Subject);
        Assert.Equal("Changed subject", type.WorkingCopy().Entries.Single().Subject);
        Assert.Equal("Mei Chen", type.LastChangedBy);
        Assert.Equal(Now, type.LastChangedAt);
        Assert.Equal(1, type.PublishedVersion);
    }

    [Fact]
    public async Task SaveDraft_EqualToPublished_IsNotADraft()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(type.PublishedSnapshot(), "Mei Chen", Now);

        Assert.True(result.IsSuccess);
        Assert.False(type.HasDraft);
    }

    [Fact]
    public async Task Publish_AppliesTheDraftAndBumpsTheVersion()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.SaveDraft(new TemplateDraft("Budget limit reached",
        [
            NotificationTypeFixture.Entry(subject: "New subject", preview: "Preview"),
            NotificationTypeFixture.Entry(channel: "in_app", subject: "Title", body: "Over budget"),
            NotificationTypeFixture.Entry(language: "pt", subject: "Assunto", body: "Olá"),
        ]), "Mei Chen", Now);

        var result = type.Publish("Rita", Now.AddHours(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, type.PublishedVersion);
        Assert.False(type.HasDraft);
        Assert.Equal(3, type.Templates.Count);
        var email = type.Templates.Single(t => t.Channel == NotificationChannel.Email && t.ContentLanguage == "en");
        Assert.Equal("New subject", email.Subject);
        Assert.Equal("Preview", email.PreviewText);
        Assert.Equal("Rita", type.LastChangedBy);
        Assert.Equal(Now.AddHours(1), type.PublishedAt);
    }

    [Fact]
    public async Task Publish_WithADisabledEntry_RemovesThatTemplate()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.AddTemplate(NotificationChannel.InApp, "default", "en", "Title", "Body", true);
        _ = type.SaveDraft(new TemplateDraft(type.Name,
        [
            NotificationTypeFixture.Entry(),
            NotificationTypeFixture.Entry(channel: "in_app", enabled: false, subject: "Title", body: "Body"),
        ]), null, Now);

        var result = type.Publish(null, Now);

        Assert.True(result.IsSuccess);
        Assert.Single(type.Templates);
        Assert.Equal(NotificationChannel.Email, type.Templates.Single().Channel);
    }

    [Fact]
    public async Task Publish_WithoutADraft_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        Assert.True(type.Publish("Rita", Now).IsFailure);
        Assert.Equal(1, type.PublishedVersion);
    }

    [Fact]
    public async Task SaveDraft_WithAnEnabledEmptyBody_FailsAndStoresNothing()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(body: "  ")]), null, Now);

        Assert.True(result.IsFailure);
        Assert.False(type.HasDraft);
    }

    [Fact]
    public async Task SaveDraft_WithDuplicateEntries_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(type.Name,
            [NotificationTypeFixture.Entry(), NotificationTypeFixture.Entry()]), null, Now);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task SaveDraft_WithAnUnknownChannel_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(channel: "Fax")]), null, Now);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task DiscardDraft_ReturnsToThePublishedContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(subject: "Other")]), null, Now);

        var result = type.DiscardDraft("Rita", Now);

        Assert.True(result.IsSuccess);
        Assert.False(type.HasDraft);
        Assert.Equal("Over budget", type.WorkingCopy().Entries.Single().Subject);
    }

    [Fact]
    public async Task Publish_KeepsSeasonalVariantsTheDraftDidNotTouch()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.AddTemplate(NotificationChannel.Email, "christmas", "en", "Merry over budget", "Ho ho", false);
        var working = type.WorkingCopy();
        var edited = working.Entries
            .Select(e => e.Variant == "default" ? e with { Subject = "Edited" } : e)
            .ToList();
        _ = type.SaveDraft(new TemplateDraft(type.Name, edited), null, Now);

        Assert.True(type.Publish(null, Now).IsSuccess);

        Assert.Equal(2, type.Templates.Count);
        Assert.Contains(type.Templates, t => t.Variant == "christmas" && t.Subject == "Merry over budget");
    }
}
