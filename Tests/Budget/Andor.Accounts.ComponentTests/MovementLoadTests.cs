using System.Net.Http.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Loading a movement to change it does not bring the account's collections along.</summary>
public sealed class MovementLoadTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task LoadingAMovement_BringsNoCategoriesMembersOrPaymentMethodsOfTheAccount()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Home");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Net");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Debit", Kind = 2 });
        var created = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = DateTime.UtcNow, Name = "NET", Value = 30, SubCategoryId = Guid.Parse(sub.Id),
                PaymentMethodId = Guid.Parse(debit.Id), StatusId = 1,
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        using var scope = _factory.Services.CreateScope();
        var movement = await scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>()
            .GetFinancialMovementByIdAsync(FinancialMovementId.Load(created.Id), TestContext.Current.CancellationToken);

        movement!.SubCategory!.Category.Should().NotBeNull();
        movement.PaymentMethod.Should().NotBeNull();
        movement.Account!.Members.Should().BeEmpty();
        movement.Account.Categories.Should().BeEmpty();
        movement.Account.SubCategories.Should().BeEmpty();
        movement.Account.PaymentMethods.Should().BeEmpty();
    }
}
