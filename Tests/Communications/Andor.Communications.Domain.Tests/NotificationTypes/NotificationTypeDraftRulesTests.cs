using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

/// <summary>Validation of the editor's working copy and what publishing does to the type itself.</summary>
public class NotificationTypeDraftRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

    private static void SetDraftJson(NotificationType type, string? json)
        => typeof(NotificationType).GetProperty(nameof(NotificationType.DraftJson))!.SetValue(type, json);

    [Theory]
    [InlineData("A")]
    [InlineData(" ")]
    public async Task SaveDraft_WithAnInvalidName_FailsAndStoresNothing(string name)
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(name, [NotificationTypeFixture.Entry()]), "Rita", Now);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(NotificationType.Name));
        Assert.False(type.HasDraft);
        Assert.Null(type.LastChangedBy);
    }

    [Fact]
    public async Task SaveDraft_WithTooLongName_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(new string('n', NotificationType.NameMaxLength + 1),
            [NotificationTypeFixture.Entry()]), null, Now);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task SaveDraft_WithAShortLanguage_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(language: "e")]), null, Now);

        Assert.Contains(result.Errors, e => e.FieldName == nameof(TemplateDraftEntry.Language));
    }

    [Fact]
    public async Task SaveDraft_WithATooLongSubject_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var subject = new string('s', NotificationTemplate.SubjectMaxLength + 1);

        var result = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(subject: subject)]), null, Now);

        Assert.Contains(result.Errors, e => e.FieldName == nameof(TemplateDraftEntry.Subject));
    }

    [Fact]
    public async Task SaveDraft_WithATooLongPreview_Fails()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var preview = new string('p', NotificationTemplate.PreviewTextMaxLength + 1);

        var result = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(preview: preview)]), null, Now);

        Assert.Contains(result.Errors, e => e.FieldName == nameof(TemplateDraftEntry.PreviewText));
    }

    [Fact]
    public async Task SaveDraft_WithADisabledEntryWithoutBody_IsAcceptedButIsNotAChange()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft(type.Name,
            [NotificationTypeFixture.Entry(), NotificationTypeFixture.Entry(channel: "push", enabled: false, body: "")]), null, Now);

        Assert.True(result.IsSuccess);
        Assert.False(type.HasDraft);
    }

    [Fact]
    public async Task SaveDraft_NormalizesEntriesAndKeepsThemSorted()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.SaveDraft(new TemplateDraft("  Budget limit reached ",
        [
            new TemplateDraftEntry("IN_APP", " en ", "  ", "Title", "  ", "Body", true),
            NotificationTypeFixture.Entry(),
        ]), null, Now);

        var entries = type.WorkingCopy().Entries;
        Assert.True(result.IsSuccess);
        Assert.Equal(["email", "in_app"], entries.Select(e => e.Channel));
        Assert.Equal("default", entries[1].Variant);
        Assert.Equal("en", entries[1].Language);
        Assert.Null(entries[1].PreviewText);
    }

    [Fact]
    public async Task SaveDraft_RenamingOnly_IsADraft_AndPublishRenamesTheType()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var snapshot = type.PublishedSnapshot();

        _ = type.SaveDraft(snapshot with { Name = "Limit reached" }, "Rita", Now);
        var result = type.Publish("Rita", Now);

        Assert.True(result.IsSuccess);
        Assert.Equal("Limit reached", type.Name);
        Assert.Equal(2, type.PublishedVersion);
    }

    [Fact]
    public async Task Publish_DisablingEveryTemplate_KeepsTheEnabledChannels()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(enabled: false)]), null, Now);

        var result = type.Publish(null, Now);

        Assert.True(result.IsSuccess);
        Assert.Empty(type.Templates);
        Assert.Equal("email,in_app", type.EnabledChannels);
    }

    [Fact]
    public async Task Publish_LimitsTheEnabledChannelsToTheOnesWithContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.SaveDraft(new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(subject: "Changed")]), null, Now);

        _ = type.Publish(null, Now);

        Assert.Equal("email", type.EnabledChannels);
    }

    [Fact]
    public async Task Publish_WithADisabledEntryForATemplateThatDoesNotExist_CreatesNothing()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        _ = type.SaveDraft(new TemplateDraft(type.Name,
            [NotificationTypeFixture.Entry(subject: "Changed"), NotificationTypeFixture.Entry(channel: "push", enabled: false)]), null, Now);

        var result = type.Publish(null, Now);

        Assert.True(result.IsSuccess);
        Assert.Single(type.Templates);
    }

    [Fact]
    public async Task Publish_OfAStoredDraftThatIsNoLongerValid_FailsAndKeepsTheLiveContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        SetDraftJson(type, """{"name":"A","entries":[]}""");

        var result = type.Publish("Rita", Now);

        Assert.True(result.IsFailure);
        Assert.True(type.HasDraft);
        Assert.Equal(1, type.PublishedVersion);
        Assert.Single(type.Templates);
    }

    [Fact]
    public async Task WorkingCopy_WithAnUnreadableDraft_FallsBackToThePublishedContent()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        SetDraftJson(type, "null");

        var copy = type.WorkingCopy();

        Assert.Equal(type.Name, copy.Name);
        Assert.Equal("Over budget", Assert.Single(copy.Entries).Subject);
    }

    [Fact]
    public async Task DiscardDraft_WithoutADraft_ChangesNothing()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var result = type.DiscardDraft("Rita", Now);

        Assert.True(result.IsSuccess);
        Assert.Null(type.LastChangedBy);
        Assert.Null(type.LastChangedAt);
    }

    [Fact]
    public async Task RecordedAuthor_IsTrimmedTruncatedAndClearedWhenBlank()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var draft = new TemplateDraft(type.Name, [NotificationTypeFixture.Entry(subject: "Changed")]);

        _ = type.SaveDraft(draft, "  " + new string('a', NotificationType.ChangedByMaxLength + 20) + "  ", Now);
        Assert.Equal(NotificationType.ChangedByMaxLength, type.LastChangedBy!.Length);

        _ = type.SaveDraft(draft, "   ", Now.AddMinutes(1));
        Assert.Null(type.LastChangedBy);
        Assert.Equal(Now.AddMinutes(1), type.LastChangedAt);
    }

    [Fact]
    public async Task SaveDraft_DifferentFromPublishedByAnEntry_StaysADraft()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        _ = type.SaveDraft(new TemplateDraft(type.Name,
            [NotificationTypeFixture.Entry(), NotificationTypeFixture.Entry(channel: "push")]), null, Now);

        Assert.True(type.HasDraft);
    }
}
