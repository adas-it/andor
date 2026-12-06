using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>A card cash advance (spec transferencias): its shape, its two effects and what it never changes.</summary>
public class CardCashAdvanceTests
{
    internal static MovementDetails Advance(MovementFixture f, decimal value = 500, DateTime? date = null, PaymentMethod? card = null)
        => new(date ?? MovementFixture.Now, "Saque no cartão", null, value, card ?? f.Card, null, Type: MovementType.Transfer,
            TransferKind: TransferKind.CardCashAdvance);

    private static void ShouldFailWith(DomainResult result, DomainErrorCode code)
        => result.Errors.Should().Contain(e => e.Error.Equals(code), string.Join(", ", result.Errors.Select(e => e.Message)));

    [Fact]
    public async Task Create_IsARealizedTransferInTheCardInvoice_ThatEntersTheBalance()
    {
        var f = await MovementFixture.CreateAsync();

        var advance = f.Created(Advance(f, date: new DateTime(2026, 9, 19, 10, 0, 0, DateTimeKind.Utc)));

        advance.Type.Should().Be(MovementType.Transfer);
        advance.TransferKind.Should().Be(TransferKind.CardCashAdvance);
        advance.IsCardCashAdvance.Should().BeTrue();
        advance.Status.Should().Be(MovementStatus.Accomplished);
        advance.IsOnCardInvoice.Should().BeTrue();
        advance.IsCreditPurchase.Should().BeFalse();
        advance.AffectsBalance.Should().BeTrue();
        advance.CountsInResult.Should().BeFalse();
        advance.CategoryParts().Should().BeEmpty();
        advance.SubCategoryId.Should().BeNull();
        (advance.InvoiceYear, advance.InvoiceMonth).Should().Be((2026, 10));
    }

    [Fact]
    public async Task Create_KeepsTheInvoiceChosenByHand()
    {
        var f = await MovementFixture.CreateAsync();

        var advance = f.Created(Advance(f) with { Invoice = new InvoicePeriod.Invoice(2026, 12) });

        advance.InvoiceMonth.Should().Be(12);
    }

    [Fact]
    public async Task Create_WithADebitMethod_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();

        ShouldFailWith(f.Create(Advance(f, card: f.Debit)).Item1, FinancialMovementErrorCode.TransferCardRequired);
    }

    [Fact]
    public async Task Create_InTheFuture_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();

        ShouldFailWith(f.Create(Advance(f, date: MovementFixture.Now.AddDays(1))).Item1, FinancialMovementErrorCode.TransferDateInFuture);
        f.Create(Advance(f, date: MovementFixture.Now.Date)).Item1.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Create_WithCategoryLinesInstallmentRecurrenceOrNoKind_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = Advance(f);

        ShouldFailWith(f.Create(advance with { SubCategory = f.Tv }).Item1, FinancialMovementErrorCode.TransferShape);
        ShouldFailWith(f.Create(advance with { Lines = [new MovementLineValues(f.Tv, 250), new MovementLineValues(f.Internet, 250)] }).Item1,
            FinancialMovementErrorCode.TransferShape);
        ShouldFailWith(f.Create(advance with { Installment = new MovementInstallment(1, 3, Guid.NewGuid()) }).Item1,
            FinancialMovementErrorCode.TransferShape);
        ShouldFailWith(f.Create(advance with { RecurrenceId = Guid.NewGuid() }).Item1, FinancialMovementErrorCode.TransferShape);
        ShouldFailWith(f.Create(advance with { TransferKind = null }).Item1, FinancialMovementErrorCode.TransferShape);
    }

    [Fact]
    public async Task Create_WithoutValueOrName_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();

        ShouldFailWith(f.Create(Advance(f, value: 0)).Item1, FinancialMovementErrorCode.ValueMustBeGreaterThanZero);
        ShouldFailWith(f.Create(Advance(f) with { Name = " " }).Item1, FinancialMovementErrorCode.NameRequired);
    }

    [Fact]
    public async Task Create_WithAnInvoicePaymentMethod_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();

        ShouldFailWith(f.Create(Advance(f, card: f.InvoicePayment)).Item1, FinancialMovementErrorCode.TransferCardRequired);
    }

    [Fact]
    public async Task Update_ChangesTheEditableFields()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));

        var result = advance.Update(Advance(f, value: 650, date: MovementFixture.Now.AddDays(-2)) with { Name = "Saque" }, f.OwnerId,
            MovementFixture.Now);

        result.IsSuccess.Should().BeTrue();
        (advance.Value, advance.Name, advance.Date).Should().Be((650m, "Saque", MovementFixture.Now.AddDays(-2)));
        advance.TransferKind.Should().Be(TransferKind.CardCashAdvance);
    }

    [Fact]
    public async Task Update_NeverChangesTheType()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));
        var expense = f.Created(f.Simple(pm: f.Card));

        ShouldFailWith(advance.Update(f.Simple(pm: f.Card), f.OwnerId, MovementFixture.Now), FinancialMovementErrorCode.TransferTypeImmutable);
        ShouldFailWith(expense.Update(Advance(f), f.OwnerId, MovementFixture.Now), FinancialMovementErrorCode.TransferTypeImmutable);
        advance.Type.Should().Be(MovementType.Transfer);
        expense.Type.Should().Be(MovementType.MoneySpending);
    }

    [Fact]
    public async Task Update_ToAFutureDate_IsRefused_AndKeepsTheValues()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));

        ShouldFailWith(advance.Update(Advance(f, value: 900, date: MovementFixture.Now.AddDays(3)), f.OwnerId, MovementFixture.Now),
            FinancialMovementErrorCode.TransferDateInFuture);

        advance.Value.Should().Be(500);
    }

    [Fact]
    public async Task History_OnCreation_WritesTheTypeAndKind_AndTheFee()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));

        var diffs = MovementState.Diff(null, MovementState.Of(advance));

        diffs.Should().ContainEquivalentOf(new MovementDiff("type", null, "transfer"));
        diffs.Should().ContainEquivalentOf(new MovementDiff("transferKind", null, "card_cash_advance"));
        MovementState.FeeDiff(12.5m).Should().Be(new MovementDiff("fee", null, "12.50"));
        MovementState.Diff(null, MovementState.Of(f.Created(f.Simple()))).Should().NotContain(d => d.Field == "type");
        MovementState.Diff(MovementState.Of(advance), MovementState.Of(advance)).Should().NotContain(d => d.Field == "type");
    }
}
