using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets.ValueObjects;
using Andor.Accounts.Domain.CashFlows.ValueObjects;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.Currencies.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.Users.ValueObjects;

namespace Andor.Accounts.Domain.Tests;

/// <summary>An identifier never holds an empty or malformed Guid, and survives a round trip through its text form.</summary>
public class IdentifierTests
{
    public sealed record IdKind(
        string Name,
        Func<Guid> New,
        Func<string, Guid> LoadText,
        Func<Guid, Guid> LoadGuid,
        Func<Guid> Empty)
    {
        public override string ToString() => Name;
    }

    public static TheoryData<IdKind> Kinds() => new()
    {
        new IdKind("AccountId", () => AccountId.New().Value, s => AccountId.Load(s).Value, g => AccountId.Load(g).Value, () => AccountId.Empty.Value),
        new IdKind("AnnualBudgetId", () => AnnualBudgetId.New().Value, s => AnnualBudgetId.Load(s).Value, g => AnnualBudgetId.Load(g).Value, () => AnnualBudgetId.Empty.Value),
        new IdKind("CashFlowId", () => CashFlowId.New().Value, s => CashFlowId.Load(s).Value, g => CashFlowId.Load(g).Value, () => CashFlowId.Empty.Value),
        new IdKind("CategoryId", () => CategoryId.New().Value, s => CategoryId.Load(s).Value, g => CategoryId.Load(g).Value, () => CategoryId.Empty.Value),
        new IdKind("FinancialMovementId", () => FinancialMovementId.New().Value, s => FinancialMovementId.Load(s).Value, g => FinancialMovementId.Load(g).Value, () => FinancialMovementId.Empty.Value),
        new IdKind("InviteId", () => InviteId.New().Value, s => InviteId.Load(s).Value, g => InviteId.Load(g).Value, () => InviteId.Empty.Value),
        new IdKind("PaymentMethodId", () => PaymentMethodId.New().Value, s => PaymentMethodId.Load(s).Value, g => PaymentMethodId.Load(g).Value, () => PaymentMethodId.Empty.Value),
        new IdKind("SubCategoryId", () => SubCategoryId.New().Value, s => SubCategoryId.Load(s).Value, g => SubCategoryId.Load(g).Value, () => SubCategoryId.Empty.Value),
        new IdKind("UserId", () => UserId.New().Value, s => UserId.Load(s).Value, g => UserId.Load(g).Value, () => UserId.Empty.Value),
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void New_GeneratesADifferentNonEmptyIdEveryTime(IdKind kind)
    {
        var first = kind.New();
        var second = kind.New();

        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(first, second);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Load_FromTheTextOfAGuid_KeepsTheValue(IdKind kind)
    {
        var guid = Guid.NewGuid();

        Assert.Equal(guid, kind.LoadText(guid.ToString()));
        Assert.Equal(guid, kind.LoadGuid(guid));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Load_FromMalformedText_Throws(IdKind kind)
        => Assert.Throws<ArgumentException>(() => kind.LoadText("not-a-guid"));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Load_FromAnEmptyGuid_Throws(IdKind kind)
        => Assert.Throws<ArgumentException>(() => kind.LoadGuid(Guid.Empty));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Empty_IsTheEmptyGuid(IdKind kind)
        => Assert.Equal(Guid.Empty, kind.Empty());
}
