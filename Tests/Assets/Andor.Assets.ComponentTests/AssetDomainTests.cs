using Andor.Assets.Domain;

namespace Andor.Assets.ComponentTests;

public class AssetDomainTests
{
    private static AssetDetails SampleDetails(decimal currentValue = 10_000m, bool hasDebt = false, decimal? debtBalance = null)
        => new(
            Name: "Tesouro Selic",
            Type: AssetType.Investment,
            Subtype: "Renda Fixa",
            CurrentValue: currentValue,
            ValueDate: new DateOnly(2026, 1, 1),
            MonthlyReturnRate: 0.9m,
            Liquidity: AssetLiquidity.Daily,
            Institution: "Nubank",
            PurchaseValue: 9_000m,
            PurchaseDate: new DateOnly(2025, 1, 1),
            HasDebt: hasDebt,
            DebtBalance: debtBalance,
            DebtMonthlyPayment: null,
            DebtEndDate: null,
            Notes: null);

    [Fact]
    public void Create_InitializesValuationAndComputesEstimatedAndNetValues()
    {
        var (result, asset) = Asset.Create(Guid.NewGuid(), SampleDetails(10_000m, hasDebt: true, debtBalance: 2_500m), DateTime.UtcNow, activeLimit: 3, currentActiveCount: 0);

        result.IsSuccess.Should().BeTrue();
        asset.Should().NotBeNull();
        asset!.Valuations.Should().ContainSingle();
        asset.ComputeEstimatedValue(1_500m).Should().Be(11_500m);
        asset.ComputeNetValue(1_500m).Should().Be(9_000m);
    }

    [Fact]
    public void Create_EnforcesPlanLimit_WhenActiveCountReachesMax()
    {
        var (result, asset) = Asset.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow, activeLimit: 3, currentActiveCount: 3);

        result.IsFailure.Should().BeTrue();
        asset.Should().BeNull();
        result.Errors.Should().Contain(e => e.Error.Equals(AssetErrorCode.PlanLimitReached));
    }

    [Fact]
    public void RecordValuation_UpdatesCurrentValueAndAppendsHistory_WhenDateIsNewer()
    {
        var (_, asset) = Asset.Create(Guid.NewGuid(), SampleDetails(10_000m), DateTime.UtcNow);
        var (res, valuation) = asset!.RecordValuation(new DateOnly(2026, 3, 1), 12_345.67m, DateTime.UtcNow);

        res.IsSuccess.Should().BeTrue();
        valuation.Should().NotBeNull();
        asset.CurrentValue.Should().Be(12_345.67m);
        asset.ValueDate.Should().Be(new DateOnly(2026, 3, 1));
        asset.Valuations.Should().HaveCount(2);
    }

    [Fact]
    public void Unarchive_EnforcesPlanLimit_WhenActiveCountReachesMax()
    {
        var (_, asset) = Asset.Create(Guid.NewGuid(), SampleDetails(), DateTime.UtcNow);
        asset!.Archive(DateTime.UtcNow);

        var res = asset.Unarchive(DateTime.UtcNow, activeLimit: 3, currentActiveCount: 3);

        res.IsFailure.Should().BeTrue();
        res.Errors.Should().Contain(e => e.Error.Equals(AssetErrorCode.PlanLimitReached));
        asset.Archived.Should().BeTrue();
    }

    [Fact]
    public void NonInvestmentAsset_DoesNotAddMovementsToEstimatedValue_AndReducesDebtByDebtPayments()
    {
        var details = new AssetDetails(
            Name: "308 SW",
            Type: AssetType.Vehicle,
            Subtype: "Car",
            CurrentValue: 11_890m,
            ValueDate: new DateOnly(2026, 2, 1),
            MonthlyReturnRate: null,
            Liquidity: AssetLiquidity.Illiquid,
            Institution: "Montepio Crédito",
            PurchaseValue: 11_890m,
            PurchaseDate: new DateOnly(2026, 2, 1),
            HasDebt: true,
            DebtBalance: 10_793.95m,
            DebtMonthlyPayment: 178.52m,
            DebtEndDate: new DateOnly(2033, 2, 1),
            Notes: null);

        var (result, vehicle) = Asset.Create(Guid.NewGuid(), details, DateTime.UtcNow);

        result.IsSuccess.Should().BeTrue();
        vehicle!.ComputeEstimatedValue(contributionsSinceValueDate: -11_890m).Should().Be(11_890m);
        vehicle.ComputeEffectiveDebtBalance(debtPaymentsSinceValueDate: 357.04m).Should().Be(10_436.91m);
        vehicle.ComputeNetValue(contributionsSinceValueDate: -11_890m, debtPaymentsSinceValueDate: 357.04m).Should().Be(1_453.09m);
        vehicle.ComputeEffectiveDebtBalance(debtPaymentsSinceValueDate: 99_999m).Should().Be(0m);
    }
}
