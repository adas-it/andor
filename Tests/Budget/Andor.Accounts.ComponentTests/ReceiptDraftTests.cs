using System.Net.Http.Headers;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The receipt photos through the API, with the right reading in place of the AI: what the app does with the card and the
/// loyalty balance once they are read. Whether the AI reads them well is in <see cref="ReceiptReadingExternalTests"/>.
/// </summary>
public sealed class ReceiptDraftTests : IAsyncLifetime
{
    private sealed class RightReadings : IDocumentExtractor
    {
        public bool IsConfigured => true;

        public Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
            => Task.FromResult(new ExtractionResult(ExtractionStatus.Ok,
                ReceiptSamples.RightReading(ReceiptSamples.Get(file.FileName), context), 1200, 300, "fake"));
    }

    private readonly AccountsApiFactory _factory = new();

    public ReceiptDraftTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IDocumentExtractor>();
        _ = services.AddSingleton<IDocumentExtractor, RightReadings>();
    };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan with
    {
        Limits = new Dictionary<string, long?>(FreePlan.Limits) { [EntitlementCatalog.Limits.AiImportsMonthly] = null },
    });

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<AiDraftOutput> DraftAsync(HttpClient owner, Guid accountId, ReceiptSample sample)
    {
        var content = new ByteArrayContent(await File.ReadAllBytesAsync(sample.Path, TestContext.Current.CancellationToken));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var form = new MultipartFormDataContent { { content, "file", sample.FileName } };
        return await ReadAsync<AiDraftOutput>(await owner.PostAsync($"v1/account/{accountId}/financial-movement/ai-draft", form,
            TestContext.Current.CancellationToken));
    }

    private async Task<(Guid AccountId, HttpClient Owner)> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync("EUR");
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput
        {
            Name = "Visa", Kind = 3, ClosingDay = 18, DueDay = 25, Last4 = ReceiptSamples.CreditLast4,
        });
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2, Last4 = ReceiptSamples.DebitLast4 });
        return (accountId, owner);
    }

    [Fact]
    public async Task EveryReceipt_GetsTheMethodOfItsCard_AndNoCurrencyNotice()
    {
        var (accountId, owner) = await CreateAsync();

        foreach (var sample in ReceiptSamples.All)
        {
            var result = await DraftAsync(owner, accountId, sample);

            // no check of the date: the app drops the ones older than two years, and these receipts will be one day
            result.Draft.Value.Should().Be(sample.Amount, sample.FileName);
            result.Draft.Currency.Should().Be("EUR", sample.FileName);
            result.Warnings.Should().NotContain(MovementDraftBuilder.Warnings.CurrencyMismatch, sample.FileName);
            // the card of the Aldi receipt is not in this account: the person picks the method
            var method = sample.Last4 switch { ReceiptSamples.CreditLast4 => "Visa", ReceiptSamples.DebitLast4 => "Débito", _ => null };
            result.Draft.PaymentMethod?.Name.Should().Be(method, sample.FileName);
            (result.Draft.PaymentMethod is null).Should().Be(method is null, sample.FileName);
        }
    }

    [Fact]
    public async Task TheGalpReceipt_KeepsTheLoyaltyBalanceApartFromWhatTheCardPaid()
    {
        var (accountId, owner) = await CreateAsync();

        var draft = (await DraftAsync(owner, accountId, ReceiptSamples.Get("2026-12-22-galp.jpg"))).Draft;

        draft.Value.Should().Be(81.23m);
        draft.Discount.Should().Be(new DraftDiscountOutput(16.58m, "store_balance"));
        draft.GrossValue.Should().Be(97.81m);
        draft.PaymentMethod!.Name.Should().Be("Débito");
    }
}
