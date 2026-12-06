using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Billing;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Spec plano-uso §2.2: GET v1/me/billing/invoices.</summary>
public sealed class BillingInvoicesTests : IAsyncLifetime
{
    private readonly SubscriptionsApiFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<List<ProviderInvoiceItem>> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        return JsonSerializer.Deserialize<DefaultResponse<List<ProviderInvoiceItem>>>(body, ComponentTestJson.Options)!.Data!;
    }

    [Fact]
    public async Task WithoutACustomer_TheListIsEmpty()
    {
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        Assert.Empty(await ReadAsync(await user.GetAsync("v1/me/billing/invoices", TestContext.Current.CancellationToken)));
        Assert.Equal(0, _factory.Payments.InvoiceListCalls);
    }

    [Fact]
    public async Task TheCustomerSeesTheirInvoices_CachedFor60Seconds()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            _ = await scope.ServiceProvider.GetRequiredService<IBillingStore>()
                .SaveCustomerAsync(SubscriptionsApiFactory.EndUser.Id, "cus_inv", CancellationToken.None);
        }

        _factory.Payments.Invoices["cus_inv"] =
        [
            new ProviderInvoiceItem("in_2", new DateTime(2026, 10, 1), "Pro", 19.90m, "EUR", "paid", "https://stripe.test/in_2.pdf"),
            new ProviderInvoiceItem("in_1", new DateTime(2026, 9, 1), "Pro", 19.90m, "EUR", "paid", "https://stripe.test/in_1.pdf"),
        ];
        using var user = _factory.CreateAuthenticatedClient(SubscriptionsApiFactory.EndUser);

        var first = await ReadAsync(await user.GetAsync("v1/me/billing/invoices?take=12", TestContext.Current.CancellationToken));
        _ = await ReadAsync(await user.GetAsync("v1/me/billing/invoices?take=12", TestContext.Current.CancellationToken));

        Assert.Equal(["in_2", "in_1"], first.Select(i => i.Id));
        Assert.Equal("https://stripe.test/in_2.pdf", first[0].PdfUrl);
        Assert.Equal(1, _factory.Payments.InvoiceListCalls);
    }

    [Fact]
    public async Task AnotherUser_DoesNotSeeTheInvoicesOfTheCustomer()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            _ = await scope.ServiceProvider.GetRequiredService<IBillingStore>()
                .SaveCustomerAsync(SubscriptionsApiFactory.EndUser.Id, "cus_owner", CancellationToken.None);
        }

        _factory.Payments.Invoices["cus_owner"] = [new ProviderInvoiceItem("in_x", DateTime.UtcNow, "Pro", 19.90m, "EUR", "paid", null)];
        using var member = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));

        Assert.Empty(await ReadAsync(await member.GetAsync("v1/me/billing/invoices", TestContext.Current.CancellationToken)));
    }
}
