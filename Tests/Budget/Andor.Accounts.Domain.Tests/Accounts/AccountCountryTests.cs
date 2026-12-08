using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.Tests.Currencies;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountCountryTests
{
    [Theory]
    [InlineData("pt", "PT")]
    [InlineData("BR", "BR")]
    [InlineData("US", "ZZ")]
    public void Normalize_KeepsSupportedCodes_AndTurnsTheRestIntoOther(string sent, string expected)
        => Assert.Equal(expected, Countries.Normalize(sent));

    [Theory]
    [InlineData("BRL", "BR")]
    [InlineData("EUR", "PT")]
    [InlineData("USD", "ZZ")]
    public void WithoutACountry_TheCurrencyIsTheGuess(string currency, string expected)
        => Assert.Equal(expected, Countries.FromCurrency(currency));

    [Fact]
    public async Task NewAccount_WithoutACountry_TakesItFromTheCurrency()
    {
        var f = await ClassificationFixture.CreateAsync(CurrencyFixture.GetEurCurrency());

        Assert.Equal(Countries.Portugal, f.Account.Country);
    }

    [Fact]
    public async Task ChangingTheCountry_LinksItsMethodsOnce_AndKeepsTheOldOnes()
    {
        var f = await ClassificationFixture.CreateAsync(CurrencyFixture.GetBrlCurrency());
        var pix = Template("payment_method_pix", PaymentMethodKind.Pix);
        var mbway = Template("payment_method_mbway", PaymentMethodKind.MbWay);
        var cash = Template("payment_method_cash", PaymentMethodKind.Cash);
        Assert.True(f.Account.AddTemplatePaymentMethod(pix, f.OwnerId).IsSuccess);
        var before = f.Account.PaymentMethods.Count;

        var result = await ChangeCountryAsync(f, Countries.Portugal, [pix, mbway, cash]);
        _ = await ChangeCountryAsync(f, Countries.Portugal, [pix, mbway, cash]);

        Assert.True(result.IsSuccess);
        Assert.Equal(Countries.Portugal, f.Account.Country);
        Assert.Equal(before + 1, f.Account.PaymentMethods.Count);
        Assert.Contains(f.Account.PaymentMethods, x => x.PaymentMethodId == mbway.Id);
        Assert.Contains(f.Account.PaymentMethods, x => x.PaymentMethodId == pix.Id);
    }

    private static Task<DomainResult> ChangeCountryAsync(ClassificationFixture f, string country, PaymentMethod[] templates)
    {
        var validator = new Mock<IAccountValidator>();
        _ = validator.Setup(v => v.ValidateUpdateAsync(It.IsAny<Account>(), It.IsAny<Name>(), It.IsAny<Description>(),
                It.IsAny<Currency>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        return f.Account.UpdateAccountDetailsAsync(f.Account.Name, new Description("x"), f.Account.Currency, f.OwnerId,
            validator.Object, TestContext.Current.CancellationToken, country, templates);
    }

    private static PaymentMethod Template(string name, PaymentMethodKind kind)
        => PaymentMethod.New(name, Description.Empty, kind, null).Item2!;
}
