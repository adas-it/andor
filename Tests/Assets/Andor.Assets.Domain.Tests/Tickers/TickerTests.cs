using Andor.Assets.Domain.Investments.Tickers;
using Andor.Assets.Domain.Investments.Tickers.ValueObjects;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Assets.Domain.Tests.Tickers;

public class TickerTests
{
    [Fact]
    public async Task NewAsync_WhenValidatorAccepts_ShouldCreateTicker()
    {
        var validator = new Mock<ITickerValidator>();
        validator
            .Setup(v => v.ValidateCreationAsync(It.IsAny<Ticker>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var id = TickerId.New();

        var (result, ticker) = await Ticker.NewAsync(id, "PETR4", 12.5m, validator.Object, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        ticker.Should().NotBeNull();
        ticker!.Id.Should().Be(id);
        ticker.Code.Should().Be("PETR4");
        ticker.Quotas.Should().Be(12.5m);
        ticker.IsDeleted.Should().BeFalse();
        ticker.Movements.Should().BeEmpty();
    }

    [Fact]
    public async Task NewAsync_WhenValidatorReportsErrors_ShouldReturnFailureAndNoTicker()
    {
        var validator = new Mock<ITickerValidator>();
        validator
            .Setup(v => v.ValidateCreationAsync(It.IsAny<Ticker>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Notification("Code", "The field Code is required.", CommonErrorCodes.Validation)]);

        var (result, ticker) = await Ticker.NewAsync(TickerId.New(), "", 1, validator.Object, TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle(e => e.FieldName == "Code");
        ticker.Should().BeNull();
    }
}
