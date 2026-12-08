using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using Andor.Foundation.Infrastructure.Outbox;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec chat-conta §1: what Accounts gives the Chat module (access, summaries, picker, the change event).</summary>
public sealed class ChatSupportTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<(FinancialMovementOutput Movement, RegisterFinancialMovementInput Input)> MovementAsync(HttpClient owner,
        Guid accountId, string name)
    {
        var category = await CreateCategoryAsync(owner, accountId, $"Cat {name}");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Sub");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = $"Débito {name}", Kind = 2 });
        var input = new RegisterFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = name, Value = 50, SubCategoryId = Guid.Parse(sub.Id), PaymentMethodId = Guid.Parse(debit.Id), StatusId = 1,
        };
        var movement = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement", input,
            ComponentTestJson.Options));
        return (movement, input);
    }

    /// <summary>The movement events the chat reads: the person acted on a movement someone else created.</summary>
    private async Task<List<MovementDomainEvent>> ChatEventsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var rows = await context.Set<OutboxMessage>().ToListAsync();
        return rows.Select(r => (Type: Type.GetType(r.Type)!, r.Content))
            .Where(r => r.Type == typeof(AccountFinancialMovementEditedDomainEvent) || r.Type == typeof(AccountFinancialMovementRemovedDomainEvent))
            .Select(r => (MovementDomainEvent)JsonSerializer.Deserialize(r.Content, r.Type)!)
            .Where(e => e.DirectChange && e.UserId != e.CreatorUserId)
            .ToList();
    }

    [Fact]
    public async Task ChatAccess_TellsMembersFromStrangers_WithNames()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        var (viewer, viewerUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var stranger = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));

        var mine = await ReadAsync<ChatAccessOutput>(await viewer.GetAsync($"v1/account/{accountId}/chat-access", TestContext.Current.CancellationToken));
        mine.IsMember.Should().BeTrue();
        mine.CanView.Should().BeTrue();
        mine.CanWrite.Should().BeTrue("viewers read and write the chat by default");
        mine.Members.Select(m => m.UserId).Should().Contain([ownerUser.Id.ToString(), viewerUser.Id.ToString()]);

        var theirs = await ReadAsync<ChatAccessOutput>(await stranger.GetAsync($"v1/account/{accountId}/chat-access", TestContext.Current.CancellationToken));
        theirs.IsMember.Should().BeFalse();
        theirs.CanView.Should().BeFalse();
    }

    [Fact]
    public async Task Summaries_IncludeDeleted_AndPicker_SearchesByName()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var (kept, _) = await MovementAsync(owner, accountId, "PADARIA");
        var (gone, _) = await MovementAsync(owner, accountId, "UBER");
        (await owner.DeleteAsync($"v1/account/{accountId}/financial-movement/{gone.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var summaries = await ReadAsync<List<FinancialMovementOutput>>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement/summaries", new MovementSummariesInput([kept.Id, gone.Id, Guid.NewGuid()]),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        summaries.Select(s => s.Name).Should().BeEquivalentTo(["PADARIA", "UBER"]);
        summaries.Single(s => s.Name == "UBER").DeletedAt.Should().NotBeNull();

        var picker = await ReadAsync<List<FinancialMovementOutput>>(await owner.GetAsync($"v1/account/{accountId}/financial-movement/picker?q=pad", TestContext.Current.CancellationToken));
        picker.Should().ContainSingle(p => p.Name == "PADARIA");
    }

    [Fact]
    public async Task ChangedByOther_IsRaised_OnlyWhenTheEditorIsNotTheCreator()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        var (editor, editorUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);
        var (movement, input) = await MovementAsync(owner, accountId, "JANTAR");

        input.Value = 60;
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/financial-movement/{movement.Id}", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
        (await ChatEventsAsync()).Should().BeEmpty("the creator changed their own movement");

        input.Value = 75;
        input.Name = "JANTAR SÁBADO";
        (await editor.PutAsJsonAsync($"v1/account/{accountId}/financial-movement/{movement.Id}", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
        var edited = (await ChatEventsAsync()).Should().ContainSingle().Subject;
        edited.MovementHistory!.Action.Should().Be(MovementEventAction.Edited);
        edited.UserId.Should().Be(editorUser.Id);
        edited.CreatorUserId.Should().Be(ownerUser.Id);
        edited.MovementHistory.Diffs.Select(d => d.Field).Should().Contain(["value", "name"]);

        (await editor.DeleteAsync($"v1/account/{accountId}/financial-movement/{movement.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ChatEventsAsync()).Should().Contain(e => e.MovementHistory!.Action == MovementEventAction.Deleted);
    }
}
