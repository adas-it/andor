using Andor.Assets.Domain.Investments.Movements;
using Andor.Assets.Domain.Investments.Movements.ValueObjects;

namespace Andor.Assets.Domain.Tests.Movements;

public class MovementTests
{
    [Fact]
    public void New_ShouldCreateMovementWithTheGivenValues()
    {
        var id = MovementId.New();
        var date = new DateTime(2026, 3, 14, 0, 0, 0, DateTimeKind.Utc);

        var (result, movement) = Movement.New(id, date, 10.5m, 4m, 42m);

        result.IsSuccess.Should().BeTrue();
        movement.Should().NotBeNull();
        movement!.Id.Should().Be(id);
        movement.Date.Should().Be(date);
        movement.Price.Should().Be(10.5m);
        movement.Quotas.Should().Be(4m);
        movement.Value.Should().Be(42m);
    }
}
