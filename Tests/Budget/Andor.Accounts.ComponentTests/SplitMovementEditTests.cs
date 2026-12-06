using System.Net.Http.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A split movement keeps exactly its lines however many times it is edited (lines are replaced, not added).</summary>
public sealed class SplitMovementEditTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task EditingASplitMovement_ReplacesItsLines_WithoutDuplicating()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Comunicação");
        var tv = await CreateSubCategoryAsync(owner, accountId, category.Id, "TV a cabo");
        var phone = await CreateSubCategoryAsync(owner, accountId, category.Id, "Telemóvel");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito direto", Kind = 2 });

        List<MovementLineInput> Lines() => [new(Guid.Parse(tv.Id), 54.20m), new(Guid.Parse(phone.Id), 21.45m)];

        var created = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = DateTime.UtcNow, Name = "MEO", Value = 75.65m, PaymentMethodId = Guid.Parse(debit.Id), StatusId = 1, Lines = Lines(),
            },
            ComponentTestJson.Options, TestContext.Current.CancellationToken));

        for (var i = 1; i <= 3; i++)
        {
            var edit = new ModifyFinancialMovementInput
            {
                Date = DateTime.UtcNow, Name = $"MEO {i}", Value = 75.65m, PaymentMethodId = Guid.Parse(debit.Id), StatusId = 1, Lines = Lines(),
            };
            var response = await owner.PutAsJsonAsync($"v1/account/{accountId}/financial-movement/{created.Id}", edit, ComponentTestJson.Options, TestContext.Current.CancellationToken);
            response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var read = await ReadAsync<FinancialMovementOutput>(await owner.GetAsync($"v1/account/{accountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken));
        read.Split!.Lines.Should().HaveCount(2);

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var rows = await context.Set<FinancialMovementLine>().AsNoTracking()
            .Where(x => x.FinancialMovementId == Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(created.Id))
            .CountAsync(TestContext.Current.CancellationToken);
        rows.Should().Be(2);
    }
}
