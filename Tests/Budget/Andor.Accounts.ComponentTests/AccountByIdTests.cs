using System.Text.Json;
using Andor.Accounts.Contracts.PaymentMethods;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>#318: the account read by id says when the first and the last movement happened.</summary>
public sealed class AccountByIdTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task FirstAndLastMovementAreDifferentDates()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Home");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Rent");
        var method = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Cash", Kind = 5 });
        var first = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        (await AddMovementAsync(owner, accountId, sub.Id, method.Id, 10, first)).EnsureSuccessStatusCode();
        (await AddMovementAsync(owner, accountId, sub.Id, method.Id, 10, first.AddMonths(2))).EnsureSuccessStatusCode();

        var body = await owner.GetStringAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken);

        var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
        data.GetProperty("firstMovement").GetDateTime().Month.Should().Be(3);
        data.GetProperty("lastMovement").GetDateTime().Month.Should().Be(5);
    }
}
