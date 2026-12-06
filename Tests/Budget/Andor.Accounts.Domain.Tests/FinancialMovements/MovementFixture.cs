using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.Tests.Accounts;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>An account with expense/income subcategories, a debit method and a card closing on the 18th.</summary>
internal sealed class MovementFixture
{
    public static readonly DateTime Now = new(2026, 9, 20, 12, 0, 0, DateTimeKind.Utc);

    public ClassificationFixture Classification { get; private init; } = null!;
    public Account Account => Classification.Account;
    public Guid OwnerId => Classification.OwnerId;
    public SubCategory Tv { get; private init; } = null!;
    public SubCategory Internet { get; private init; } = null!;
    public SubCategory Salary { get; private init; } = null!;
    public PaymentMethod Debit { get; private init; } = null!;
    public PaymentMethod Card { get; private init; } = null!;
    public PaymentMethod InvoicePayment => Classification.InvoicePayment;

    public static async Task<MovementFixture> CreateAsync()
    {
        var f = await ClassificationFixture.CreateAsync();
        Category telecom = f.CustomCategory("Comunicação");
        Category income = f.CustomCategory("Renda", MovementType.MoneyDeposit);
        return new MovementFixture
        {
            Classification = f,
            Tv = f.CustomSubCategory(telecom, "TV a Cabo"),
            Internet = f.CustomSubCategory(telecom, "Internet"),
            Salary = f.CustomSubCategory(income, "Salário"),
            Debit = f.CustomPaymentMethod("Débito automático", PaymentMethodKind.AutomaticDebit),
            Card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(18, 25, 5000, null, "#7E57C2")),
        };
    }

    public MovementDetails Simple(decimal value = 95, PaymentMethod? pm = null, DateTime? date = null, SubCategory? sub = null)
        => new(date ?? Now, "MEO", null, value, pm ?? Debit, MovementStatus.Accomplished, SubCategory: sub ?? Tv);

    public MovementDetails Split(params (SubCategory Sub, decimal Value)[] lines)
        => new(Now, "MEO", "fatura set", lines.Sum(l => l.Value), Debit, MovementStatus.Accomplished,
            Lines: lines.Select(l => new MovementLineValues(l.Sub, l.Value)).ToList());

    public (DomainResult, FinancialMovement?) Create(MovementDetails details, DateTime? now = null)
        => FinancialMovement.Create(Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.New(), details, Account, OwnerId,
            now ?? Now);

    /// <summary>A valid movement (throws when the details are refused).</summary>
    public FinancialMovement Created(MovementDetails details, DateTime? now = null)
        => Create(details, now) is (_, { } movement) ? movement : throw new InvalidOperationException("The movement was refused.");
}
