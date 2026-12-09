using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>A purchase paid with more than one method: how the total is shared out.</summary>
public class SplitPaymentValuesTests
{
    private static PaymentMethod Method(string name, PaymentMethodKind kind = PaymentMethodKind.Debit)
        => PaymentMethod.New(name, Description.Empty, kind, AccountId.New(),
            kind == PaymentMethodKind.Credit ? new CreditCardDetails(18, 25, null, null, null) : null).Item2!;

    private static SplitPayment Pay(PaymentMethod method, decimal? value = null) => new(method, value);

    [Fact]
    public void TheLastPaymentTakesTheRest()
    {
        var food = Method("Vale Alimenta√ß√£o");
        var visa = Method("Visa", PaymentMethodKind.Credit);

        Account.SplitValues(200m, [Pay(food, 165m), Pay(visa)]).Should().Equal(165m, 35m);
        Account.SplitValues(200m, [Pay(food, 165m), Pay(visa, 35m)]).Should().Equal(165m, 35m);
    }

    [Fact]
    public void ThreeMethodsAreTheMost_AndTheyMustDiffer()
    {
        var a = Method("MÈtodo A");
        var b = Method("MÈtodo B");
        var c = Method("MÈtodo C");
        var d = Method("MÈtodo D");

        Account.SplitValues(100m, [Pay(a, 10m), Pay(b, 20m), Pay(c)]).Should().Equal(10m, 20m, 70m);
        Account.SplitValues(100m, [Pay(a, 10m), Pay(b, 20m), Pay(c, 30m), Pay(d)]).Should().BeNull();
        Account.SplitValues(100m, [Pay(a)]).Should().BeNull();
        Account.SplitValues(100m, [Pay(a, 10m), Pay(a)]).Should().BeNull();
    }

    [Theory]
    [InlineData(100, 100)]   // nothing left for the last
    [InlineData(100, 120)]   // more than the total
    [InlineData(100, 0)]
    [InlineData(100, -5)]
    public void TheValuesBeforeTheLastMustBePositiveAndLeaveSomething(int total, int first)
    {
        var a = Method("MÈtodo A");
        var b = Method("MÈtodo B");

        Account.SplitValues(total, [Pay(a, first), Pay(b)]).Should().BeNull();
    }

    [Fact]
    public void ValuesAreInCents_AndTheLastCannotContradictTheRest()
    {
        var a = Method("MÈtodo A");
        var b = Method("MÈtodo B");

        Account.SplitValues(100m, [Pay(a, 10.005m), Pay(b)]).Should().BeNull();
        Account.SplitValues(100m, [Pay(a, 10m), Pay(b, 80m)]).Should().BeNull();
        Account.SplitValues(100m, [Pay(a)]).Should().BeNull();
        Account.SplitValues(100m, [Pay(a, null), Pay(b)]).Should().BeNull();
    }
}
