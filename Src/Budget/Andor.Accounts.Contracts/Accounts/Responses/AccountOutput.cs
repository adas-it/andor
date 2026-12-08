namespace Andor.Accounts.Contracts.Accounts.Responses;

public record AccountOutput
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "";
    public string? Description { get; set; } = "";
    public CurrencyOutput Currency { get; set; } = new(string.Empty, string.Empty, string.Empty);
    /// <summary>ISO 3166-1 alpha-2: <c>BR</c>, <c>PT</c> or <c>ZZ</c> (other).</summary>
    public string Country { get; set; } = "ZZ";

    public bool Deleted { get; set; }
    public DateTime? FirstMovement { get; set; }
    public DateTime? LastMovement { get; set; }
    public List<ParticipantOutput> Participants { get; set; } = [];

    /// <summary>First month the budget is planned for; null until chosen at onboarding.</summary>
    public AccountStartMonthOutput? StartMonth { get; set; }

    /// <summary>The money the account had before its first movement.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>Spec configuracoes-conta: counts for the "Suas contas" column and the header.</summary>
    public int MemberCount { get; set; }

    public int PendingInvites { get; set; }

    /// <summary>The caller's role key in this account (1 Viewer, 2 Editor, 3 Owner); 0 when not a member.</summary>
    public int MyRole { get; set; }

    public bool IsBillingOwner { get; set; }

    public string? BillingOwnerUserId { get; set; }
}

public record AccountStartMonthOutput(int Year, int Month);

public record CurrencyOutput(
    string Id,
    string Name,
    string Iso,
    string? Symbol = null
);

public record ParticipantOutput
{
    public string Id { get; set; } = string.Empty;
    public PermissionTypeOutput PermissionType { get; set; } = new(0, string.Empty);

    /// <summary>From the member profile read model (filled by the queries).</summary>
    public string? Name { get; set; }

    public string? Initials { get; set; }

    /// <summary>Known once the member used the app.</summary>
    public string? Email { get; set; }
}

public record PermissionTypeOutput(int Key, string Name);
