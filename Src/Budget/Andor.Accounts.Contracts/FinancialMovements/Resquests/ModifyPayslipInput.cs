namespace Andor.Accounts.Contracts.FinancialMovements.Resquests;

/// <summary>
/// Body of <c>PUT .../financial-movement/{id}/payslip</c>: a payslip edited as one thing, all or nothing. The day, the
/// status and the repetition are of the payslip; the movements are its incomes and deductions.
/// </summary>
public record ModifyPayslipInput
{
    public DateTime Date { get; init; }

    public int StatusId { get; init; }

    /// <summary>True starts repeating every month, false stops (from this month), null keeps it as it is.</summary>
    public bool? RepeatMonthly { get; init; }

    /// <summary>A payslip that repeats: "este e os próximos" (true) or "só este" (false).</summary>
    public bool ApplyToFuture { get; init; }

    /// <summary>Planned payslip: it marks itself as realized on its date; null keeps it as it is.</summary>
    public bool? AutoRealize { get; init; }

    /// <summary>The movements changed or added. One of the payslip that is not here keeps its own values.</summary>
    public List<PayslipMovementInput> Movements { get; init; } = [];

    /// <summary>The movements taken out of the payslip: they go to the trash.</summary>
    public List<Guid> RemovedIds { get; init; } = [];
}

/// <summary>One income or deduction; without <see cref="Id"/> it is a new one.</summary>
public record PayslipMovementInput
{
    public Guid? Id { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public decimal Value { get; init; }

    /// <summary>Leave empty when <see cref="Lines"/> is sent.</summary>
    public Guid? SubCategoryId { get; init; }

    public List<MovementLineInput>? Lines { get; init; }

    public Guid PaymentMethodId { get; init; }
}
