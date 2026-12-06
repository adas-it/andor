using Andor.Assets.Domain.Investments.Tickers;
using Andor.Assets.Domain.Investments.Tickers.ValueObjects;

namespace Andor.Assets.Domain.Tests.Tickers;

public class TickerValidatorTests
{
    private static async Task<Ticker> NewTickerAsync(string code)
    {
        var (_, ticker) = await Ticker.NewAsync(TickerId.New(), code, 1, new TickerValidator(), TestContext.Current.CancellationToken);
        return ticker ?? throw new InvalidOperationException("The ticker was not created.");
    }

    [Fact]
    public async Task ValidateCreationAsync_WithCode_ShouldReturnNoNotifications()
    {
        var ticker = await NewTickerAsync("VALE3");

        var notifications = await new TickerValidator().ValidateCreationAsync(ticker, TestContext.Current.CancellationToken);

        notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateUpdateAsync_ShouldReturnNoNotifications()
    {
        var ticker = await NewTickerAsync("VALE3");

        var notifications = await new TickerValidator().ValidateUpdateAsync(ticker, TestContext.Current.CancellationToken);

        notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task NewAsync_WithRealValidator_ShouldSucceed()
    {
        var (result, ticker) = await Ticker.NewAsync(TickerId.New(), "ITUB4", 3, new TickerValidator(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        ticker.Should().NotBeNull();
    }
}
