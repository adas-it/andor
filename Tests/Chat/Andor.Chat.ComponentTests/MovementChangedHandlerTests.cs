using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.ComponentTests.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Chat.ComponentTests;

/// <summary>Accounts' "movement changed by another member" event turned into system lines of the "Geral".</summary>
public sealed class MovementChangedHandlerTests : IAsyncLifetime
{
    private static readonly TestUser Lucas = new(Guid.Parse("10000000-0000-0000-0000-000000000001"), "Users");
    private static readonly TestUser Ana = new(Guid.Parse("10000000-0000-0000-0000-000000000002"), "Users");

    private readonly ChatApiFactory _factory = new();
    private readonly Guid _account = Guid.NewGuid();
    private readonly Guid _movement = Guid.NewGuid();

    public ValueTask InitializeAsync()
    {
        _factory.Accounts.Member(_account, Lucas, "Lucas Silva");
        _factory.Accounts.Member(_account, Ana, "Ana Souza");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private MovementChangedByOtherMessage Message(string action = "edited", Guid? account = null, Guid? editor = null, params ChatChangeOutput[] changes)
        => new()
        {
            Id = account ?? _account, UserId = editor ?? Ana.Id, CreatorUserId = Lucas.Id, MovementId = _movement, MovementName = "Jantar",
            Action = action, Changes = [.. changes],
        };

    private async Task HandleAsync(MovementChangedByOtherMessage message)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMovementChangedHandler>().HandleAsync(message, TestContext.Current.CancellationToken);
    }

    private async Task<IReadOnlyList<ChatMessageOutput>> GeralAsync()
        => (await (await _factory.CreateAuthenticatedClient(Lucas).GetAsync($"v1/account/{_account}/messages", TestContext.Current.CancellationToken))
            .DataAsync<ChatMessagesOutput>()).Items;

    [Fact]
    public async Task Message_without_an_account_is_ignored()
    {
        await HandleAsync(Message(account: Guid.Empty, changes: new ChatChangeOutput("value", "1", "2")));

        (await GeralAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Edit_without_any_change_is_ignored()
    {
        await HandleAsync(Message());

        (await GeralAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Deletion_writes_a_line_even_without_field_changes_and_is_not_folded_into_later_edits()
    {
        await HandleAsync(Message("deleted"));
        await HandleAsync(Message(changes: new ChatChangeOutput("value", "1", "2")));

        var lines = await GeralAsync();
        lines.Should().HaveCount(2);
        lines[0].System!.Action.Should().Be("deleted");
        lines[0].Text.Should().Be("Alguém excluiu \"Jantar\"");
        lines[1].System!.Action.Should().Be("edited");
    }
}
