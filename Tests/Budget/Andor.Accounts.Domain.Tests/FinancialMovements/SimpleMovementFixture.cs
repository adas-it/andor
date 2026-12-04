using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.MovementStatuses;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

internal static class SimpleMovementFixture
{
    /// <summary>A movement with a single subcategory, named after its description.</summary>
    public static (Andor.Foundation.Domain.ValuesObjects.DomainResult, FinancialMovement?) New(
        DateTime date, string description, SubCategory subCategory, PaymentMethod paymentMethod, Account account, decimal value)
        => FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(date, description, description, value, paymentMethod, MovementStatus.Expected, SubCategory: subCategory),
            account, Guid.Empty, DateTime.UtcNow);
}
