using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Application.Queries;

/// <summary>
/// What shows as one row. A payslip: the deductions fold into the main income (the largest one; another income paid
/// somewhere else, like a meal card, stays a row of its own, so the bank row matches the statement). A card cash
/// advance: its fee folds into it. Only when all the parts are in the list: a filter that leaves some out shows the
/// matching movements one by one.
/// </summary>
public sealed class MovementRows
{
    private readonly Dictionary<FinancialMovementId, List<FinancialMovement>> _deductions = [];

    public HashSet<FinancialMovementId> Folded { get; } = [];

    public IReadOnlyList<FinancialMovement> DeductionsOf(FinancialMovementId id) => _deductions.GetValueOrDefault(id) ?? [];

    /// <param name="listed">What the filters kept.</param>
    /// <param name="all">The same list before the filters.</param>
    public static MovementRows Of(IReadOnlyCollection<FinancialMovement> listed, IEnumerable<FinancialMovement> all)
    {
        var rows = new MovementRows();
        var kept = listed.Select(x => x.Id).ToHashSet();
        rows.Folded.UnionWith(listed
            .Where(x => (x.IsAdvanceFee || x.IsExtraPayment) && kept.Contains(x.ParentMovementId!.Value))
            .Select(x => x.Id));
        foreach (var payslip in all.Where(x => x.PayslipId != null).GroupBy(x => x.PayslipId))
        {
            var main = payslip.Where(x => x.Type == MovementType.MoneyDeposit).OrderByDescending(x => x.Value).FirstOrDefault();
            var deductions = payslip.Where(x => x.Type == MovementType.MoneySpending).OrderByDescending(x => x.Value).ToList();
            if (main is null || deductions.Count == 0 || !kept.Contains(main.Id) || !deductions.TrueForAll(x => kept.Contains(x.Id)))
            {
                continue;
            }

            rows._deductions[main.Id] = deductions;
            rows.Folded.UnionWith(deductions.Select(x => x.Id));
        }

        return rows;
    }

    /// <summary>Puts the deductions and the net on the rows of the main incomes.</summary>
    public void Attach(IReadOnlyList<FinancialMovementOutput> rows, IReadOnlyList<FinancialMovementOutput> deductions)
    {
        var outputs = deductions.ToDictionary(x => x.Id);
        foreach (var row in rows)
        {
            var own = DeductionsOf(FinancialMovementId.Load(row.Id)).Select(x => outputs[x.Id.Value]).ToList();
            if (own.Count > 0)
            {
                row.Payslip = row.Payslip! with { Net = row.Value - own.Sum(x => x.Value), Deductions = own };
            }
        }
    }
}
