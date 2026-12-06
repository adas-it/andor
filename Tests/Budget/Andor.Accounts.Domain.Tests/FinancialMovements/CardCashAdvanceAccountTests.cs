using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.Tests.SubCategories;
using Andor.Authorizations.Domain.Entitlements;
using static Andor.Accounts.Domain.Tests.FinancialMovements.CardCashAdvanceTests;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>The account side of a card cash advance: its fee, the cascade to the fee, the plan limit.</summary>
public class CardCashAdvanceAccountTests
{
    private static SubCategory LinkBankFees(MovementFixture f)
    {
        var bankFees = SubCategoryFixture.GetTemplateSubCategory(name: SubCategory.BankFeesTemplateName, category: f.Classification.TemplateCategory);
        f.Account.AddTemplateSubCategory(bankFees, f.OwnerId).IsSuccess.Should().BeTrue();
        f.Account.ClearEvents();
        return bankFees;
    }

    private static FinancialMovement Fee(MovementFixture f, FinancialMovement advance, SubCategory sub, decimal value = 12.5m)
        => f.Created(new MovementDetails(advance.Date, "Taxa do saque", null, value, advance.RequiredPaymentMethod, MovementStatus.Accomplished,
            SubCategory: sub, Invoice: new InvoicePeriod.Invoice(advance.InvoiceYear ?? 0, advance.InvoiceMonth ?? 0)));

    private static (FinancialMovement Advance, FinancialMovement Fee) AddedWithFee(MovementFixture f)
    {
        var advance = f.Created(Advance(f));
        var fee = Fee(f, advance, LinkBankFees(f));
        f.Account.AddCardCashAdvance(advance, fee, f.OwnerId).IsSuccess.Should().BeTrue();
        f.Account.ClearEvents();
        return (advance, fee);
    }

    [Fact]
    public async Task TransferFeeSubCategory_IsTheLinkedBankFeesTemplate()
    {
        var f = await MovementFixture.CreateAsync();
        f.Account.TransferFeeSubCategory().Should().BeNull();

        var bankFees = LinkBankFees(f);

        f.Account.TransferFeeSubCategory().Should().BeSameAs(bankFees);
    }

    [Fact]
    public async Task AddWithFee_LinksTheFeeToTheAdvance_AndRaisesOneEventEach()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));
        var fee = Fee(f, advance, LinkBankFees(f));

        var result = f.Account.AddCardCashAdvance(advance, fee, f.OwnerId);

        result.IsSuccess.Should().BeTrue();
        fee.ParentMovementId.Should().Be(advance.Id);
        (fee.Date, fee.PaymentMethodId, fee.InvoiceYear, fee.InvoiceMonth).Should()
            .Be((advance.Date, advance.PaymentMethodId, advance.InvoiceYear, advance.InvoiceMonth));
        fee.CountsInResult.Should().BeTrue();
        fee.IsCreditPurchase.Should().BeTrue();
        f.Account.Events.OfType<AccountFinancialMovementAddedDomainEvent>().Select(e => e.FinancialMovementId)
            .Should().Equal(advance.Id, fee.Id);
        f.Account.Events.OfType<AccountFinancialMovementAddedDomainEvent>().First().AffectsBalance.Should().BeTrue();
    }

    [Fact]
    public async Task AddWithoutFee_RaisesOneEvent()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));

        f.Account.AddCardCashAdvance(advance, null, f.OwnerId).IsSuccess.Should().BeTrue();

        f.Account.Events.OfType<AccountFinancialMovementAddedDomainEvent>().Should().ContainSingle();
    }

    [Theory]
    [InlineData(true, 1, false)]
    [InlineData(true, 0, true)]
    [InlineData(false, 1, true)]
    [InlineData(false, 2, false)]
    public async Task EachMovement_CountsInTheMonthlyLimit(bool withFee, long inMonth, bool allowed)
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));
        var fee = withFee ? Fee(f, advance, LinkBankFees(f)) : null;
        f.Account.ClearEvents();

        var result = f.Account.AddCardCashAdvance(advance, fee, f.OwnerId, new LimitValue(2), inMonth);

        result.IsSuccess.Should().Be(allowed);
        if (!allowed)
        {
            result.Errors.Should().Contain(e => e.Error.Equals(AccountErrorCode.PlanLimitReached));
            f.Account.Events.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Add_WithAnInactiveCard_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));
        _ = f.Account.SetPaymentMethodActive(f.Card.Id, false, f.OwnerId);
        f.Classification.Reset();

        var result = f.Account.AddCardCashAdvance(advance, null, f.OwnerId);

        result.Errors.Should().Contain(e => e.Error.Equals(FinancialMovementErrorCode.PaymentMethodInactive));
    }

    [Fact]
    public async Task Add_OfAnExpense_OrWithATransferAsFee_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));

        f.Account.AddCardCashAdvance(f.Created(f.Simple(pm: f.Card)), null, f.OwnerId).Errors
            .Should().Contain(e => e.Error.Equals(FinancialMovementErrorCode.TransferFeeInvalid));
        f.Classification.Reset();
        f.Account.AddCardCashAdvance(advance, f.Created(Advance(f)), f.OwnerId).Errors
            .Should().Contain(e => e.Error.Equals(FinancialMovementErrorCode.TransferFeeInvalid));
    }

    [Fact]
    public async Task Delete_TakesTheFeeAlong_WithItsOwnEvent()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, fee) = AddedWithFee(f);

        var (result, children) = f.Account.RemoveFinancialMovementWithChildren(advance, f.OwnerId, [fee]);

        result.IsSuccess.Should().BeTrue();
        children.Should().ContainSingle().Which.Should().BeSameAs(fee);
        fee.IsDeleted.Should().BeTrue();
        fee.DeletedAt.Should().Be(advance.DeletedAt);
        f.Account.Events.OfType<AccountFinancialMovementRemovedDomainEvent>().Select(e => e.FinancialMovementId)
            .Should().Equal(advance.Id, fee.Id);
    }

    [Fact]
    public async Task DeleteTheFeeAlone_LeavesTheAdvance()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, fee) = AddedWithFee(f);

        var (result, children) = f.Account.RemoveFinancialMovementWithChildren(fee, f.OwnerId, []);

        result.IsSuccess.Should().BeTrue();
        children.Should().BeEmpty();
        advance.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Delete_ByANonMember_IsRefused_AndTouchesNoChild()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, fee) = AddedWithFee(f);

        var (result, children) = f.Account.RemoveFinancialMovementWithChildren(advance, Guid.NewGuid(), [fee]);

        result.IsFailure.Should().BeTrue();
        children.Should().BeEmpty();
        advance.IsDeleted.Should().BeFalse();
        fee.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Restore_BringsBackTheFeeDeletedWithIt_NotOneDeletedBefore()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, fee) = AddedWithFee(f);
        _ = f.Account.RemoveFinancialMovementWithChildren(advance, f.OwnerId, [fee]);
        f.Account.ClearEvents();

        var (result, children) = f.Account.RestoreFinancialMovementWithChildren(advance, f.OwnerId, DateTime.UtcNow, null, [fee]);

        result.IsSuccess.Should().BeTrue();
        children.Should().ContainSingle();
        fee.IsDeleted.Should().BeFalse();
        f.Account.Events.OfType<AccountFinancialMovementAddedDomainEvent>().Should().HaveCount(2);

        // a fee deleted on its own before the advance stays in the trash when the advance comes back
        _ = fee.Delete(f.OwnerId, DateTime.UtcNow.AddMinutes(-5));
        _ = f.Account.RemoveFinancialMovementWithChildren(advance, f.OwnerId, [fee]);
        var (_, again) = f.Account.RestoreFinancialMovementWithChildren(advance, f.OwnerId, DateTime.UtcNow, null, [fee]);
        again.Should().BeEmpty();
        fee.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task RestoreTheFee_WhileTheAdvanceIsInTheTrash_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, fee) = AddedWithFee(f);
        _ = f.Account.RemoveFinancialMovementWithChildren(advance, f.OwnerId, [fee]);

        var (result, _) = f.Account.RestoreFinancialMovementWithChildren(fee, f.OwnerId, DateTime.UtcNow, advance, []);

        result.Errors.Should().Contain(e => e.Error.Equals(FinancialMovementErrorCode.TransferParentInvalid));
        fee.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task AttachFee_ToALiveAdvanceWithoutFee()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(Advance(f));
        f.Account.AddCardCashAdvance(advance, null, f.OwnerId).IsSuccess.Should().BeTrue();
        var fee = f.Created(f.Simple(pm: f.Card));

        f.Account.AttachFee(fee, advance, []).IsSuccess.Should().BeTrue();

        fee.ParentMovementId.Should().Be(advance.Id);
    }

    [Fact]
    public async Task AttachFee_ToAnythingElse_IsRefused()
    {
        var f = await MovementFixture.CreateAsync();
        var (advance, existingFee) = AddedWithFee(f);
        var expense = f.Created(f.Simple());

        void Refused(FinancialMovement fee, FinancialMovement? parent, IReadOnlyCollection<FinancialMovement> children)
        {
            f.Classification.Reset();
            f.Account.AttachFee(fee, parent, children).Errors.Should().Contain(e => e.Error.Equals(FinancialMovementErrorCode.TransferParentInvalid));
            fee.ParentMovementId.Should().BeNull();
        }

        Refused(f.Created(f.Simple()), advance, [existingFee]);
        Refused(f.Created(f.Simple()), null, []);
        Refused(f.Created(f.Simple()), expense, []);
        Refused(f.Created(f.Simple(sub: f.Salary)), advance, []);
        Refused(f.Created(Advance(f)), advance, []);
        f.Classification.Reset();
        f.Account.RemoveFinancialMovementWithChildren(advance, f.OwnerId, [existingFee]).Result.IsSuccess.Should().BeTrue();
        Refused(f.Created(f.Simple()), advance, []);
    }

    [Fact]
    public async Task Type_DecidesTheResult_NotThePaymentMethod()
    {
        var f = await MovementFixture.CreateAsync();

        f.Created(Advance(f)).CountsInResult.Should().BeFalse();
        f.Created(f.Simple(pm: f.Card)).CountsInResult.Should().BeTrue();
        MovementResult.Counts(MovementType.Transfer, PaymentMethodKind.Credit).Should().BeFalse();
    }
}
