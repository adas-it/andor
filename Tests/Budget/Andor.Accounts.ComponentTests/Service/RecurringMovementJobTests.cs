using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Service.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Accounts.ComponentTests.Service;

public class RecurringMovementJobTests
{
    private readonly Mock<IRecurringMovementQueries> _queries = new();
    private readonly Mock<IRecurringMovementsService> _service = new();

    private RecurringMovementJob NewJob()
    {
        var provider = new ServiceCollection()
            .AddSingleton(_queries.Object)
            .AddSingleton(_service.Object)
            .AddLogging()
            .AddScoped<RecurringMovementsRunner>()
            .BuildServiceProvider();
        return new RecurringMovementJob(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<RecurringMovementJob>.Instance);
    }

    [Fact]
    public async Task Run_GeneratesTheMovementsOfEveryAccountWithARecurrenceAndSumsThem()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        _ = _queries.Setup(q => q.AccountsWithActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync([first, second]);
        _ = _service.Setup(s => s.GenerateAsync(AccountId.Load(first), It.IsAny<CancellationToken>())).ReturnsAsync(3);
        _ = _service.Setup(s => s.GenerateAsync(AccountId.Load(second), It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var changed = await NewJob().RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(5, changed);
    }

    [Fact]
    public async Task Run_WhenOneAccountFails_TheOthersAreStillGenerated()
    {
        var broken = Guid.NewGuid();
        var healthy = Guid.NewGuid();
        _ = _queries.Setup(q => q.AccountsWithActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync([broken, healthy]);
        _ = _service.Setup(s => s.GenerateAsync(AccountId.Load(broken), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("bad data"));
        _ = _service.Setup(s => s.GenerateAsync(AccountId.Load(healthy), It.IsAny<CancellationToken>())).ReturnsAsync(4);

        var changed = await NewJob().RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(4, changed);
    }

    [Fact]
    public async Task Run_WithoutAnyRecurrence_ChangesNothing()
    {
        _ = _queries.Setup(q => q.AccountsWithActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var changed = await NewJob().RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, changed);
        _service.VerifyNoOtherCalls();
    }
}
