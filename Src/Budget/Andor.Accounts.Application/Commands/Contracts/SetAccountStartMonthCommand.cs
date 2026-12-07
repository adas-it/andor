using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;

namespace Andor.Accounts.Application.Commands.Contracts;

public record SetAccountStartMonthCommand(AccountId Id, int Year, int Month,
    ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;

public record ReorderClassificationCommand(AccountId Id, bool SubCategories, IReadOnlyList<Guid> Ids,
    ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;

public record SetAccountOpeningBalanceCommand(AccountId Id, decimal OpeningBalance,
    ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;
