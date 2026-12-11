using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountUpdatePaymentMethodTests
{
    [Fact]
    public async Task CustomCard_UpdatesItsFields_KindStays()
    {
        var f = await ClassificationFixture.CreateAsync();
        var card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(18, 25, 1000, null, "#7E57C2"));

        var result = f.Account.UpdatePaymentMethod(card.Id, "Nubank Ultravioleta", null,
            new CreditCardDetails(20, 27, 8000, f.OwnerId, "#E53935"), null, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Nubank Ultravioleta", card.Name.Value);
        Assert.Equal(20, card.ClosingDay);
        Assert.Equal(8000, card.Limit);
        Assert.Equal(f.OwnerId, card.HolderUserId);
        Assert.Equal(PaymentMethodKind.Credit, card.Kind);
    }

    [Fact]
    public async Task ClosingDayChanged_TheEventCarriesIt_OtherEditsDoNot()
    {
        var f = await ClassificationFixture.CreateAsync();
        var card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(9, 25, null, null, null));

        f.Account.UpdatePaymentMethod(card.Id, "Nubank", null, new CreditCardDetails(8, 25, null, null, null), null, f.OwnerId);
        f.Account.UpdatePaymentMethod(card.Id, "Nubank Roxo", null, new CreditCardDetails(8, 25, null, null, null), null, f.OwnerId);

        var changes = f.Account.Events.OfType<AccountClassificationChangedDomainEvent>().Select(e => e.ClosingDay).ToList();
        Assert.Equal([new CardClosingDayChange(9, 8), null], changes.TakeLast(2));
    }

    [Fact]
    public async Task InvalidCardFields_KeepThePreviousValues()
    {
        var f = await ClassificationFixture.CreateAsync();
        var card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(18, 25, 1000, null, null));

        var result = f.Account.UpdatePaymentMethod(card.Id, "Nubank", null, new CreditCardDetails(40, 25, 1000, null, null), null, f.OwnerId);

        Assert.True(result.IsFailure);
        Assert.Equal(18, card.ClosingDay);
    }

    [Fact]
    public async Task Template_OnlyGetsADisplayName()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdatePaymentMethod(f.TemplatePaymentMethod.Id, "Dinheiro vivo", null, null, null, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Dinheiro vivo", f.Account.PaymentMethods.Single(x => x.PaymentMethodId == f.TemplatePaymentMethod.Id).EffectiveName);
        Assert.Equal("payment_method_a_cash", f.TemplatePaymentMethod.Name.Value);
    }

    [Fact]
    public async Task InvoicePayment_IsLocked()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdatePaymentMethod(f.InvoicePayment.Id, "Fatura", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodLocked));
    }

    [Fact]
    public async Task HolderOutsideTheAccount_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(18, 25, null, null, null));

        var result = f.Account.UpdatePaymentMethod(card.Id, "Nubank", null, new CreditCardDetails(18, 25, null, Guid.NewGuid(), null), null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.HolderNotMember));
    }
}
