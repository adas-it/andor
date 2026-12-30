using System.Net;
using System.Net.Http.Json;
using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Tasks.ComponentTests;

/// <summary>Movements linked straight to a project count as paid in its plan summary.</summary>
public sealed class ProjectMovementsInPlanTests
{
    private const int Deposit = 1;
    private const int Spending = 2;

    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _projectId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<IAccountsGateway> _gateway = new();
    private readonly TasksService _service;

    public ProjectMovementsInPlanTests()
    {
        _ = _gateway.Setup(g => g.GetPlanningAccessAsync(_accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(_accountId, true, true, true, _userId, "EUR", 10, 10, 20));
        var context = new TasksContext(new DbContextOptionsBuilder<TasksContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _service = new TasksService(new TaskRepository(context), _gateway.Object, TimeProvider.System);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProjectWithoutTasks_CountsItsLinkedMovementsAsPaid()
    {
        SetMovements(new(Guid.NewGuid(), 800m, Spending), new(Guid.NewGuid(), 250m, Spending), new(Guid.NewGuid(), 50m, Deposit));

        var summary = await GetSummaryAsync();

        summary.Paid.Should().Be(1000m);
        summary.Total.Should().Be(1000m);
        summary.Missing.Should().Be(0m);
        summary.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task MovementOfAPaidTask_IsCountedOnce()
    {
        var taskMovementId = Guid.NewGuid();
        _ = _gateway.Setup(g => g.CreateExpectedMovementAsync(_accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(taskMovementId);
        var created = await _service.CreateAsync(new CreateTaskRequest(
            _accountId, "Install", null, new DateOnly(2026, 6, 1), null, _projectId, 300m, Guid.NewGuid(), null), _userId, Token);
        _ = await _service.PayAsync(
            _accountId, created.Data!.Id, new PayTaskRequest(300m, new DateOnly(2026, 6, 1), _userId), _userId, Token);
        SetMovements(new(taskMovementId, 300m, Spending), new(Guid.NewGuid(), 120m, Spending));

        (await GetSummaryAsync()).Paid.Should().Be(420m);
    }

    [Fact]
    public async Task ReservingMoney_AnswersWithTheLinkedMovementsToo()
    {
        SetMovements(new ProjectMovementDto(Guid.NewGuid(), 90m, Spending));

        var result = await _service.AddReservationAsync(
            _accountId, (int)PlanSubjectType.Project, _projectId, new CreateReservationRequest(10m), _userId, null, Token);

        result.Data!.Paid.Should().Be(90m);
        result.Data.Saved.OnAccount.Should().Be(10m);
    }

    [Fact]
    public async Task AccountsDown_SaysThatTheMovementsAreUnavailable()
    {
        _ = _gateway.Setup(g => g.GetProjectMovementsAsync(_accountId, _projectId, Token))
            .ReturnsAsync((IReadOnlyCollection<ProjectMovementDto>?)null);

        (await GetSummaryAsync()).Warnings.Should().Equal("movements-unavailable");
    }

    [Fact]
    public async Task Gateway_ReadsOnlyRealizedMovements_AndIsNullOnFailure()
    {
        var realizedId = Guid.NewGuid();
        var answer = new
        {
            data = new
            {
                goalId = _projectId,
                totalAmount = 75m,
                movements = new[]
                {
                    new { id = realizedId, value = 75m, statusCode = "realized", type = new { key = Spending, name = "money-spending" } },
                    new { id = Guid.NewGuid(), value = 30m, statusCode = "planned", type = new { key = Spending, name = "money-spending" } },
                },
            },
        };

        var movements = await CreateGateway(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(answer) })
            .GetProjectMovementsAsync(_accountId, _projectId, Token);
        movements.Should().Equal(new ProjectMovementDto(realizedId, 75m, Spending));

        (await CreateGateway(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))
            .GetProjectMovementsAsync(_accountId, _projectId, Token)).Should().BeNull();
        (await CreateGateway(_ => throw new HttpRequestException("down"))
            .GetProjectMovementsAsync(_accountId, _projectId, Token)).Should().BeNull();
        (await CreateGateway(_ => throw new TaskCanceledException("timeout"))
            .GetProjectMovementsAsync(_accountId, _projectId, Token)).Should().BeNull();
    }

    private static AccountsGateway CreateGateway(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(new HttpClient(new AnswerHandler(answer)) { BaseAddress = new Uri("https://accounts.local/") }, new HttpContextAccessor());

    private void SetMovements(params ProjectMovementDto[] movements)
        => _gateway.Setup(g => g.GetProjectMovementsAsync(_accountId, _projectId, Token)).ReturnsAsync(movements);

    private async Task<PlanSummaryOutput> GetSummaryAsync()
        => (await _service.GetPlanSummariesAsync(_accountId, (int)PlanSubjectType.Project, [_projectId], null, Token)).Data!.Single();

    private sealed class AnswerHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }
}
