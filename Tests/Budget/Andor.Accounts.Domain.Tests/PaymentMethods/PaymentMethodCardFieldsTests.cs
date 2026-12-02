using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.Errors;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.PaymentMethods;

public class PaymentMethodCardFieldsTests
{
    private static (DomainResult, PaymentMethod?) Card(int closing, int due, decimal? limit = 1000, string? color = "#7E57C2")
        => PaymentMethod.New("Nubank", Description.Empty, PaymentMethodKind.Credit, AccountId.New(),
            new CreditCardDetails(closing, due, limit, null, color));

    [Fact]
    public void Credit_WithValidFields_KeepsThem()
    {
        var (result, card) = Card(18, 25);

        Assert.True(result.IsSuccess);
        Assert.Equal(18, card!.ClosingDay);
        Assert.Equal(25, card.DueDay);
        Assert.Equal(1000, card.Limit);
        Assert.Equal("#7E57C2", card.Color);
        Assert.True(card.IsCredit);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(32, 10)]
    [InlineData(10, 0)]
    [InlineData(10, 32)]
    public void Credit_WithDaysOutOf1To31_Fails(int closing, int due)
    {
        var (result, _) = Card(closing, due);

        Assert.Contains(result.Errors, e => e.Error.Equals(PaymentMethodErrorCode.InvalidCardDays));
    }

    [Fact]
    public void Credit_WithoutDays_Fails()
    {
        var (result, _) = PaymentMethod.New("Nubank", Description.Empty, PaymentMethodKind.Credit, AccountId.New());

        Assert.Contains(result.Errors, e => e.Error.Equals(PaymentMethodErrorCode.InvalidCardDays));
    }

    [Fact]
    public void Credit_WithNegativeLimit_Fails()
        => Assert.Contains(Card(10, 20, limit: -1).Item1.Errors, e => e.Error.Equals(PaymentMethodErrorCode.InvalidLimit));

    [Fact]
    public void Credit_WithoutLimit_IsAccepted()
        => Assert.True(Card(10, 20, limit: null).Item1.IsSuccess);

    [Fact]
    public void Color_MustBeHex()
        => Assert.Contains(Card(10, 20, color: "purple").Item1.Errors, e => e.Error.Equals(PaymentMethodErrorCode.InvalidColor));

    [Fact]
    public void NonCredit_IgnoresCardFields()
    {
        var (result, pm) = PaymentMethod.New("Débito", Description.Empty, PaymentMethodKind.Debit, AccountId.New(),
            new CreditCardDetails(10, 20, 500, Guid.NewGuid(), null));

        Assert.True(result.IsSuccess);
        Assert.Null(pm!.ClosingDay);
        Assert.Null(pm.DueDay);
        Assert.Null(pm.Limit);
        Assert.Null(pm.HolderUserId);
    }

    [Fact]
    public void InvoicePayment_IsLocked()
    {
        var (_, pm) = PaymentMethod.New("payment_method_invoice_payment", Description.Empty, PaymentMethodKind.InvoicePayment, null);

        Assert.True(pm!.IsLocked);
    }
}
