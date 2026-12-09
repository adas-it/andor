using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.Errors;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.PaymentMethods;

/// <summary>The last 4 digits of a card, used to recognize it in a statement or receipt.</summary>
public class PaymentMethodLast4Tests
{
    private static (DomainResult, PaymentMethod?) Make(PaymentMethodKind kind, string? last4)
        => PaymentMethod.New("Nubank", Description.Empty, kind, AccountId.New(), new CreditCardDetails(18, 25, null, null, null, last4));

    [Theory]
    [InlineData(PaymentMethodKind.Credit)]
    [InlineData(PaymentMethodKind.Debit)]
    public void A_credit_or_debit_card_keeps_its_last_4_digits(PaymentMethodKind kind)
    {
        var (result, method) = Make(kind, " 1234 ");

        Assert.True(result.IsSuccess);
        Assert.Equal("1234", method!.Last4);
    }

    [Theory]
    [InlineData(PaymentMethodKind.Pix)]
    [InlineData(PaymentMethodKind.Cash)]
    [InlineData(PaymentMethodKind.Boleto)]
    public void Other_methods_have_no_last_4_digits(PaymentMethodKind kind)
    {
        var (_, method) = Make(kind, "1234");

        Assert.Null(method!.Last4);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("١٢٣٤")]
    public void Anything_but_exactly_4_digits_is_refused(string last4)
    {
        var (result, _) = Make(PaymentMethodKind.Credit, last4);

        Assert.Contains(result.Errors, e => e.Error.Equals(PaymentMethodErrorCode.InvalidLast4));
    }

    [Fact]
    public void Empty_means_none_and_an_update_can_change_or_clear_it()
    {
        var (_, card) = Make(PaymentMethodKind.Credit, "");
        Assert.Null(card!.Last4);

        Assert.True(card.Update("Nubank", null, new CreditCardDetails(18, 25, null, null, null, "9876"), null).IsSuccess);
        Assert.Equal("9876", card.Last4);

        Assert.True(card.Update("Nubank", null, new CreditCardDetails(18, 25, null, null, null, null), null).IsSuccess);
        Assert.Null(card.Last4);
    }

    [Fact]
    public void A_refused_update_keeps_the_previous_digits()
    {
        var (_, card) = Make(PaymentMethodKind.Credit, "1111");

        Assert.True(card!.Update("Nubank", null, new CreditCardDetails(18, 25, null, null, null, "22"), null).IsFailure);
        Assert.Equal("1111", card.Last4);
    }
}
