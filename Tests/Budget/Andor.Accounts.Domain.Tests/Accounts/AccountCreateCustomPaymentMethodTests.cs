using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.Tests.Currencies;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountCreateCustomPaymentMethodTests
{
    [Fact]
    public async Task CreditCard_WithMemberHolder_IsCreated()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.CreateCustomPaymentMethod("Nubank", Description.Empty, PaymentMethodKind.Credit,
            new CreditCardDetails(18, 25, 5000, f.OwnerId, "#7E57C2"), null, f.OwnerId);

        Assert.True(result.IsSuccess);
        var card = f.Account.PaymentMethods.Last();
        Assert.Equal(PaymentMethodKind.Credit, card.RequiredPaymentMethod.Kind);
        Assert.Equal(f.OwnerId, card.RequiredPaymentMethod.HolderUserId);
        Assert.True(card.IsActive);
    }

    [Fact]
    public async Task CreditCard_WithHolderOutsideTheAccount_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.CreateCustomPaymentMethod("Nubank", Description.Empty, PaymentMethodKind.Credit,
            new CreditCardDetails(18, 25, null, Guid.NewGuid(), null), null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.HolderNotMember));
    }

    [Fact]
    public async Task InvoicePayment_CannotBeCreated()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.CreateCustomPaymentMethod("Fatura", Description.Empty, PaymentMethodKind.InvoicePayment, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodKindNotAllowed));
    }

    [Fact]
    public async Task Pix_OnlyInBrazilianAccounts()
    {
        var brl = await ClassificationFixture.CreateAsync(CurrencyFixture.GetBrlCurrency());
        var eur = await ClassificationFixture.CreateAsync(CurrencyFixture.GetEurCurrency());

        Assert.True(brl.Account.CreateCustomPaymentMethod("Pix Inter", Description.Empty, PaymentMethodKind.Pix, null, null, brl.OwnerId).IsSuccess);
        Assert.Contains(eur.Account.CreateCustomPaymentMethod("Pix", Description.Empty, PaymentMethodKind.Pix, null, null, eur.OwnerId).Errors,
            e => e.Error.Equals(AccountErrorCode.PaymentMethodKindNotAllowed));
    }

    [Theory]
    [InlineData(PaymentMethodKind.MbWay, false)]
    [InlineData(PaymentMethodKind.MultibancoReference, false)]
    [InlineData(PaymentMethodKind.Boleto, true)]
    [InlineData(PaymentMethodKind.Debit, true)]
    public async Task LocalKinds_FollowTheCountryOfTheAccount(PaymentMethodKind kind, bool allowedInBrazil)
    {
        var brazil = await ClassificationFixture.CreateAsync(CurrencyFixture.GetBrlCurrency());
        var portugal = await ClassificationFixture.CreateAsync(CurrencyFixture.GetEurCurrency());

        Assert.Equal(allowedInBrazil,
            brazil.Account.CreateCustomPaymentMethod("Local", Description.Empty, kind, null, null, brazil.OwnerId).IsSuccess);
        Assert.Equal(kind != PaymentMethodKind.Boleto,
            portugal.Account.CreateCustomPaymentMethod("Local", Description.Empty, kind, null, null, portugal.OwnerId).IsSuccess);
    }

    [Theory]
    [InlineData("Nubank")]
    [InlineData("NUBANK")]
    public async Task RepeatedName_Fails(string name)
    {
        var f = await ClassificationFixture.CreateAsync();
        _ = f.CustomPaymentMethod("Nubank");

        var result = f.Account.CreateCustomPaymentMethod(name, Description.Empty, PaymentMethodKind.Debit, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodNameAlreadyExists));
    }
}
