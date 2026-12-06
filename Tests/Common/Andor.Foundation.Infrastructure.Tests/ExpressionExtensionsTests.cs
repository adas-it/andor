using System.Linq.Expressions;

namespace Andor.Foundation.Infrastructure.Tests;

public class ExpressionExtensionsTests
{
    private sealed record Row(string Owner, int Amount);

    private static readonly Row[] Rows =
    [
        new("ana", 10),
        new("ana", 500),
        new("bob", 10),
        new("bob", 500),
    ];

    [Fact]
    public void Or_MatchesRowsSatisfyingEitherSide()
    {
        Expression<Func<Row, bool>> isAna = r => r.Owner == "ana";
        Expression<Func<Row, bool>> isBig = r => r.Amount > 100;

        var combined = isAna.Or(isBig);

        Rows.Where(combined.Compile()).Should().Equal(Rows[0], Rows[1], Rows[3]);
    }

    [Fact]
    public void Or_ReusesOneParameterForBothSides_SoItCanBeUsedAsAQuery()
    {
        Expression<Func<Row, bool>> isBob = r => r.Owner == "bob";
        Expression<Func<Row, bool>> isSmall = r => r.Amount < 100;

        var combined = isBob.Or(isSmall);

        combined.Parameters.Should().ContainSingle();
        Rows.AsQueryable().Where(combined).Should().Equal(Rows[0], Rows[2], Rows[3]);
    }

    [Fact]
    public void Or_ChainsAcrossMoreThanTwoExpressions()
    {
        Expression<Func<Row, bool>> none = r => false;

        var combined = none
            .Or(r => r.Owner == "ana" && r.Amount == 10)
            .Or(r => r.Owner == "bob" && r.Amount == 500);

        Rows.Where(combined.Compile()).Should().Equal(Rows[0], Rows[3]);
    }
}
