using System.Security.Claims;
using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using Andor.Goals.RestApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Andor.Goals.ComponentTests;

public sealed class TravelProjectPlanningTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubAccountsGateway(bool canView = true, bool canEdit = true) : IAccountsGateway
    {
        public Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct)
            => Task.FromResult<PlanningAccessDto?>(new PlanningAccessDto(accountId, true, canView, canEdit, Guid.NewGuid(), "EUR", null, null, null));

        public Task<IReadOnlyCollection<CategoryLinkSummaryDto>?> GetCategoryLinksAsync(Guid accountId, CancellationToken ct)
            => Task.FromResult<IReadOnlyCollection<CategoryLinkSummaryDto>?>([]);

        public Task<IReadOnlyCollection<GoalMovementOutput>?> GetGoalMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct)
            => Task.FromResult<IReadOnlyCollection<GoalMovementOutput>?>([]);
    }

    private sealed class StubAssetsGateway : IAssetsGateway
    {
        public Task<IReadOnlyDictionary<Guid, AssetSnapshotDto>?> GetAssetsBatchAsync(Guid accountId, IReadOnlyCollection<Guid> assetIds, CancellationToken ct)
            => Task.FromResult<IReadOnlyDictionary<Guid, AssetSnapshotDto>?>(new Dictionary<Guid, AssetSnapshotDto>());
    }

    private static (GoalsContext Context, GoalsService Service, GoalsController Controller) CreateSut(bool canView = true, bool canEdit = true)
    {
        var options = new DbContextOptionsBuilder<GoalsContext>()
            .UseInMemoryDatabase($"goals-travel-{Guid.NewGuid():N}")
            .Options;
        var context = new GoalsContext(options);
        var repository = new GoalRepository(context);
        var time = new FixedTimeProvider(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var service = new GoalsService(repository, new StubAccountsGateway(canView, canEdit), new StubAssetsGateway(), time);
        var controller = new GoalsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "test"))
                }
            }
        };
        return (context, service, controller);
    }

    private static async Task<Guid> CreateTripAsync(GoalsService service, Guid accountId)
    {
        var created = await service.CreateAsync(new CreateGoalRequest(
            accountId, "Viagem Algarve", (int)GoalKind.Project, 2500m, new DateOnly(2027, 7, 20),
            null, null, null, StartDate: new DateOnly(2027, 7, 10), People: 3, TemplateKey: "trip"), CancellationToken.None);
        Assert.NotNull(created.Data);
        return created.Data!.Id;
    }

    [Fact]
    public async Task Quotes_CanBeCreatedUpdatedSelectedAndDeleted_AndSelectingRejectsSiblings()
    {
        var (context, service, controller) = CreateSut();
        await using var ctx = context;
        var accountId = Guid.NewGuid();
        var goalId = await CreateTripAsync(service, accountId);

        var q1 = await service.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest(
            "Aluguel de carro", (int)QuoteCategory.CarRental, "Europcar", "Compacto automático", 310m,
            Currency: "eur", ConvertedAmount: 310m, Status: (int)QuoteStatus.Shortlisted,
            Url: "https://example.com/europcar", CancellationUntil: new DateOnly(2027, 7, 5),
            Pros: "Seguro total", Cons: "Porta-malas pequeno", MetadataJson: "{\"deposit\":\"300\"}"), CancellationToken.None);
        var q2 = await service.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest(
            "Aluguel de carro", (int)QuoteCategory.CarRental, "Hertz", "SUV", 385m), CancellationToken.None);
        var q3 = await service.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest(
            "Hospedagem", (int)QuoteCategory.Lodging, "Hotel Sol", "Quarto família", 920m), CancellationToken.None);

        Assert.NotNull(q1.Data);
        Assert.NotNull(q2.Data);
        Assert.NotNull(q3.Data);

        var updated = await service.UpdateQuoteAsync(accountId, goalId, q1.Data!.Id, new UpsertProjectQuoteRequest(
            "Aluguel de carro", (int)QuoteCategory.CarRental, "Europcar", "Compacto automático + cadeirinha", 325m,
            Currency: "EUR", ConvertedAmount: 325m, Status: (int)QuoteStatus.Shortlisted,
            Url: "https://example.com/europcar-2"), CancellationToken.None);
        Assert.Equal(325m, updated.Data!.Amount);

        var taskId = Guid.NewGuid();
        var selected = await service.SelectQuoteAsync(accountId, goalId, q1.Data.Id,
            new SelectProjectQuoteRequest(taskId, "CAR-9988"), CancellationToken.None);
        Assert.Equal((int)QuoteStatus.Selected, selected.Data!.Status);
        Assert.Equal(taskId, selected.Data.LinkedTaskId);
        Assert.Equal("CAR-9988", selected.Data.BookingCode);

        var ws = await service.GetWorkspaceAsync(accountId, goalId, CancellationToken.None);
        Assert.Equal(3, ws.Data!.Quotes.Count);
        Assert.Equal((int)QuoteStatus.Rejected, ws.Data.Quotes.Single(x => x.Id == q2.Data!.Id).Status);
        Assert.Equal((int)QuoteStatus.Researching, ws.Data.Quotes.Single(x => x.Id == q3.Data!.Id).Status);

        Assert.IsType<OkObjectResult>(await controller.GetWorkspaceAsync(accountId, goalId, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.SelectQuoteAsync(accountId, goalId, q1.Data.Id, new SelectProjectQuoteRequest(Guid.Empty, ""), CancellationToken.None));
        Assert.IsType<NoContentResult>(await controller.DeleteQuoteAsync(accountId, goalId, q2.Data!.Id, CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.DeleteQuoteAsync(accountId, goalId, Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.UpdateQuoteAsync(accountId, goalId, Guid.NewGuid(),
            new UpsertProjectQuoteRequest("G", 1, "P", "T", 10m), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.SelectQuoteAsync(accountId, goalId, Guid.NewGuid(), null, CancellationToken.None));
    }

    [Fact]
    public async Task ItineraryAndChecklist_FullLifecycleAndValidationAndEraser()
    {
        var (context, service, controller) = CreateSut();
        await using var ctx = context;
        var accountId = Guid.NewGuid();
        var goalId = await CreateTripAsync(service, accountId);

        // Itinerary CRUD via controller
        var addIt = await controller.AddItineraryItemAsync(accountId, goalId, new UpsertTripItineraryItemRequest(
            DayNumber: 1, TimeSlot: (int)ItineraryTimeSlot.Morning, StartTime: "09:30", SortOrder: 1,
            Kind: (int)ItineraryKind.CarRental, Title: "Retirar carro no aeroporto",
            LocationName: "Aeroporto de Faro", MapUrl: "https://maps.google.com/?q=Faro",
            Notes: "Levar CNH e cartão", EstimatedAmount: 325m, Currency: "eur",
            BookingStatus: (int)ItineraryBookingStatus.Booked, BookingCode: "CAR-9988"), CancellationToken.None);
        Assert.IsType<OkObjectResult>(addIt);

        var idea = await service.AddItineraryItemAsync(accountId, goalId, new UpsertTripItineraryItemRequest(
            DayNumber: null, TimeSlot: (int)ItineraryTimeSlot.Afternoon, StartTime: null, SortOrder: 0,
            Kind: (int)ItineraryKind.Activity, Title: "Passeio de barco Benagil",
            EstimatedAmount: 90m, BookingStatus: (int)ItineraryBookingStatus.Idea), CancellationToken.None);
        Assert.NotNull(idea.Data);

        var updIt = await controller.UpdateItineraryItemAsync(accountId, goalId, idea.Data!.Id, new UpsertTripItineraryItemRequest(
            DayNumber: 2, TimeSlot: (int)ItineraryTimeSlot.Morning, StartTime: "10:00", SortOrder: 1,
            Kind: (int)ItineraryKind.Activity, Title: "Passeio de barco Benagil",
            EstimatedAmount: 95m, BookingStatus: (int)ItineraryBookingStatus.Booked, BookingCode: "BEN-12"), CancellationToken.None);
        Assert.IsType<OkObjectResult>(updIt);
        Assert.IsType<NotFoundObjectResult>(await controller.UpdateItineraryItemAsync(accountId, goalId, Guid.NewGuid(),
            new UpsertTripItineraryItemRequest(1, 1, null, 0, 1, "X"), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.DeleteItineraryItemAsync(accountId, goalId, Guid.NewGuid(), CancellationToken.None));

        // Checklist CRUD + Toggle via controller
        var addCl = await service.AddChecklistItemAsync(accountId, goalId, new UpsertProjectChecklistItemRequest(
            (int)ChecklistCategory.Documents, "Passaportes", "Ana", false, 1), CancellationToken.None);
        Assert.NotNull(addCl.Data);

        Assert.IsType<OkObjectResult>(await controller.UpdateChecklistItemAsync(accountId, goalId, addCl.Data!.Id,
            new UpsertProjectChecklistItemRequest((int)ChecklistCategory.Documents, "Passaportes e CNH", "Bruno", false, 1), CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.ToggleChecklistItemAsync(accountId, goalId, addCl.Data.Id,
            new ToggleProjectChecklistItemRequest(true), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.ToggleChecklistItemAsync(accountId, goalId, Guid.NewGuid(),
            new ToggleProjectChecklistItemRequest(true), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.UpdateChecklistItemAsync(accountId, goalId, Guid.NewGuid(),
            new UpsertProjectChecklistItemRequest(1, "X"), CancellationToken.None));
        Assert.IsType<NotFoundObjectResult>(await controller.DeleteChecklistItemAsync(accountId, goalId, Guid.NewGuid(), CancellationToken.None));

        var ws = await service.GetWorkspaceAsync(accountId, goalId, CancellationToken.None);
        Assert.Equal(2, ws.Data!.Itinerary.Count);
        Assert.Single(ws.Data.Checklist);
        Assert.True(ws.Data.Checklist[0].IsDone);

        // Delete endpoints
        Assert.IsType<NoContentResult>(await controller.DeleteItineraryItemAsync(accountId, goalId, idea.Data.Id, CancellationToken.None));
        Assert.IsType<NoContentResult>(await controller.DeleteChecklistItemAsync(accountId, goalId, addCl.Data.Id, CancellationToken.None));

        // Re-add one of each and verify GoalsDataEraser removes them
        _ = await service.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest("Voo", (int)QuoteCategory.Flight, "TAP", "Ida/Volta", 400m), CancellationToken.None);
        _ = await service.AddChecklistItemAsync(accountId, goalId, new UpsertProjectChecklistItemRequest((int)ChecklistCategory.Clothing, "Casaco"), CancellationToken.None);
        var eraser = new GoalsDataEraser(context);
        await eraser.EraseAsync(accountId, CancellationToken.None);
        Assert.Empty(context.ProjectQuotes);
        Assert.Empty(context.TripItineraryItems);
        Assert.Empty(context.ProjectChecklistItems);
    }

    [Fact]
    public async Task WorkspaceValidationAndPermissions_RejectInvalidInputsAndReadOnlyUsers()
    {
        var (context, service, _) = CreateSut();
        await using var ctx = context;
        var accountId = Guid.NewGuid();
        var goalId = await CreateTripAsync(service, accountId);

        var badQuote = await service.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest(
            "", 99, "", "", -5m, Currency: "EURO", ConvertedAmount: -1m, Status: 99, Url: "ftp://bad"), CancellationToken.None);
        Assert.True(badQuote.IsFailure);

        var badIt = await service.AddItineraryItemAsync(accountId, goalId, new UpsertTripItineraryItemRequest(
            DayNumber: 0, TimeSlot: 99, StartTime: "25:99", SortOrder: 0, Kind: 99, Title: "",
            MapUrl: "javascript:alert(1)", EstimatedAmount: -10m, Currency: "XX", BookingStatus: 99), CancellationToken.None);
        Assert.True(badIt.IsFailure);

        var badCl = await service.AddChecklistItemAsync(accountId, goalId, new UpsertProjectChecklistItemRequest(
            99, "", new string('a', 90)), CancellationToken.None);
        Assert.True(badCl.IsFailure);

        var missingGoalWs = await service.GetWorkspaceAsync(accountId, Guid.NewGuid(), CancellationToken.None);
        Assert.True(missingGoalWs.IsFailure);

        var (roCtx, roSvc, _) = CreateSut(canView: false, canEdit: false);
        await using var _ro = roCtx;
        Assert.True((await roSvc.GetWorkspaceAsync(accountId, goalId, CancellationToken.None)).IsFailure);
        Assert.True((await roSvc.AddQuoteAsync(accountId, goalId, new UpsertProjectQuoteRequest("G", 1, "P", "T", 10m), CancellationToken.None)).IsFailure);
        Assert.True((await roSvc.AddItineraryItemAsync(accountId, goalId, new UpsertTripItineraryItemRequest(1, 1, null, 0, 1, "T"), CancellationToken.None)).IsFailure);
        Assert.True((await roSvc.AddChecklistItemAsync(accountId, goalId, new UpsertProjectChecklistItemRequest(1, "T"), CancellationToken.None)).IsFailure);
    }
}
