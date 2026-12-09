using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

public sealed class PaymentMethodLast4Tests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task TheLast4OfACardIsSavedReturnedAndChanged()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();

        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput
        {
            Name = "Nubank", Kind = 3, ClosingDay = 18, DueDay = 25, Last4 = "4321",
        });
        card.Last4.Should().Be("4321");

        var updated = await ReadAsync<PaymentMethodOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/payment-method/{card.Id}",
            new UpdatePaymentMethodInput { Name = "Nubank", ClosingDay = 18, DueDay = 25, Last4 = "9999" }, ComponentTestJson.Options));
        updated.Last4.Should().Be("9999");

        var cleared = await ReadAsync<PaymentMethodOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/payment-method/{card.Id}",
            new UpdatePaymentMethodInput { Name = "Nubank", ClosingDay = 18, DueDay = 25 }, ComponentTestJson.Options));
        cleared.Last4.Should().BeNull();
    }

    [Fact]
    public async Task WrongDigitsAreRefused()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();

        var response = await owner.PostAsJsonAsync($"v1/account/{accountId}/payment-method",
            new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 18, DueDay = 25, Last4 = "12" }, ComponentTestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
