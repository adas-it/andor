using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary><c>CountsInResult</c>: transfers and invoice payments stay out of income, expenses and categories.</summary>
public class MovementCountsInResultTests
{
    public static TheoryData<int, PaymentMethodKind?, bool> Cases => new()
    {
        { 2, PaymentMethodKind.Debit, true },
        { 2, PaymentMethodKind.Credit, true },
        { 1, PaymentMethodKind.Pix, true },
        { 2, null, true },
        { 2, PaymentMethodKind.InvoicePayment, false },
        { 3, PaymentMethodKind.Credit, false },
        { 3, null, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Counts_LeavesOutTransfersAndInvoicePayments(int type, PaymentMethodKind? kind, bool expected)
        => MovementResult.Counts(MovementType.GetByKey<MovementType>(type), kind).Should().Be(expected);

    [Fact]
    public async Task Movement_CountsInResult_FollowsTheRule()
    {
        var f = await MovementFixture.CreateAsync();
        var expense = f.Created(f.Simple());
        var card = f.Created(f.Simple(pm: f.Card));
        var payment = f.Created(InvoicePayment(f));

        expense.CountsInResult.Should().BeTrue();
        card.CountsInResult.Should().BeTrue();
        payment.CountsInResult.Should().BeFalse();
        payment.CountsInCategories.Should().BeFalse();
    }

    [Fact]
    public async Task Query_KeepsTheSameMovementsAsTheInMemoryRule()
    {
        var f = await MovementFixture.CreateAsync();
        var movements = new[]
        {
            f.Created(f.Simple()),
            f.Created(f.Simple(pm: f.Card)),
            f.Created(f.Simple(sub: f.Salary)),
            f.Created(InvoicePayment(f)),
        };

        var kept = movements.AsQueryable().CountsInResult().ToList();

        kept.Should().Equal(movements.Where(m => m.CountsInResult));
        kept.Should().HaveCount(3);
    }

    [Fact]
    public void Transfer_IsNotACategoryType()
    {
        MovementType.Transfer.IsCategoryType.Should().BeFalse();
        MovementType.MoneySpending.IsCategoryType.Should().BeTrue();
        MovementType.MoneyDeposit.IsCategoryType.Should().BeTrue();
        MovementType.Undefined.IsCategoryType.Should().BeFalse();
    }

    private static MovementDetails InvoicePayment(MovementFixture f)
        => new(MovementFixture.Now, "PAGAMENTO FATURA", null, 100, f.InvoicePayment, MovementStatus.Accomplished,
            Invoice: new InvoicePeriod.Invoice(2026, 9), InvoiceCard: f.Card);
}
