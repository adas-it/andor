using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application.Queries;

namespace Andor.Accounts.Application.Queries.Contracts;

public record ListPaymentMethodsQuery : SearchInput
{
    public AccountId AccountId { get; set; }
    /// <summary>Discontinued (entrada/saída); ignored.</summary>
    public int? Type { get; set; }

    /// <summary><c>PaymentMethodKind</c> filter.</summary>
    public int? Kind { get; set; }

    /// <summary>False (default) for the pickers; the settings screen asks for the inactive ones too.</summary>
    public bool IncludeInactive { get; set; }
}
