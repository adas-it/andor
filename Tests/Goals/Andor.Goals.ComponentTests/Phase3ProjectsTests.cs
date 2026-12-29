using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Andor.Goals.ComponentTests;

public sealed class Phase3ProjectsTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
    private sealed class StubAccountsGateway(bool canEdit = true) : IAccountsGateway
    {
        public Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct)
            => Task.FromResult<PlanningAccessDto?>(new PlanningAccessDto(accountId, true, true, canEdit, Guid.NewGuid(), "EUR", null, null, null));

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

    private static (GoalsContext Context, GoalsService Service) CreateSut()
    {
        var options = new DbContextOptionsBuilder<GoalsContext>()
            .UseInMemoryDatabase($"goals-phase3-{Guid.NewGuid():N}")
            .Options;
        var context = new GoalsContext(options);
        var repository = new GoalRepository(context);
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
        var service = new GoalsService(repository, new StubAccountsGateway(), new StubAssetsGateway(), time, new InMemoryGoalCoverStorage());
        return (context, service);
    }

    [Fact]
    public async Task Project_AllowsZeroBudget_AndPersistsDatesPeopleDetailsAppearanceNotesAndCover()
    {
        var (context, service) = CreateSut();
        await using var _ = context;
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var created = await service.CreateAsync(new CreateGoalRequest(
            accountId,
            "Lisbon Trip",
            (int)GoalKind.Project,
            0m,
            new DateOnly(2027, 7, 20),
            null,
            null,
            "Summer holiday",
            StartDate: new DateOnly(2027, 7, 10),
            People: 4,
            TemplateKey: "trip",
            Color: "#3b82f6",
            CoverScene: 2,
            Priority: 4,
            IsFavorite: true,
            Details: [new GoalDetailFieldDto("Hotel", "Bairro Alto")]), CancellationToken.None);

        Assert.NotNull(created.Data);
        Assert.Equal(0m, created.Data!.TargetAmount);
        Assert.Equal(new DateOnly(2027, 7, 10), created.Data.StartDate);
        Assert.Equal(4, created.Data.People);
        Assert.Equal("trip", created.Data.TemplateKey);
        Assert.Equal("#3b82f6", created.Data.Color);
        Assert.Equal((byte)2, created.Data.CoverScene);
        Assert.True(created.Data.IsFavorite);
        Assert.Single(created.Data.Details!);

        var appearance = await service.UpdateAppearanceAsync(accountId, created.Data.Id, new UpdateGoalAppearanceRequest(
            Color: "#10b981",
            CoverScene: 1,
            Priority: 5,
            IsFavorite: false), CancellationToken.None);
        Assert.NotNull(appearance.Data);
        Assert.Equal("#10b981", appearance.Data!.Color);
        Assert.Equal((byte)5, appearance.Data.Priority);
        Assert.False(appearance.Data.IsFavorite);

        var note = await service.AddNoteAsync(accountId, created.Data.Id, userId, new CreateGoalNoteRequest("Booked flights"), CancellationToken.None);
        Assert.NotNull(note.Data);
        Assert.Equal("Booked flights", note.Data!.Text);

        using var ms = new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A]);
        var uploaded = await service.UploadCoverAsync(accountId, created.Data.Id, ms, "image/png", ms.Length, CancellationToken.None);
        Assert.NotNull(uploaded.Data);
        Assert.True(uploaded.Data!.HasCover);

        var downloaded = await service.GetCoverAsync(accountId, created.Data.Id, CancellationToken.None);
        Assert.NotNull(downloaded.Data);
        Assert.Equal("image/png", downloaded.Data!.ContentType);

        var batch = await service.BatchLookupAsync(new GoalBatchLookupRequest(accountId, [created.Data.Id]), CancellationToken.None);
        Assert.NotNull(batch.Data);
        var item = Assert.Single(batch.Data!);
        Assert.Equal(new DateOnly(2027, 7, 10), item.StartDate);
        Assert.Equal(new DateOnly(2027, 7, 20), item.Deadline);
        Assert.Equal("#10b981", item.Color);
        Assert.Equal((byte)1, item.CoverScene);

        var deletedCover = await service.DeleteCoverAsync(accountId, created.Data.Id, CancellationToken.None);
        Assert.False(deletedCover.Data!.HasCover);

        var deletedNote = await service.DeleteNoteAsync(accountId, created.Data.Id, note.Data.Id, CancellationToken.None);
        Assert.Empty(deletedNote.Errors!);

        var deleted = await service.DeleteAsync(accountId, created.Data.Id, CancellationToken.None, userId);
        Assert.Empty(deleted.Errors!);
        Assert.Single(context.OutboxMessages);
        Assert.Equal("GoalDeletedEvent", context.OutboxMessages.Single().Type);
    }

    [Fact]
    public async Task SaveGoal_StillRejectsZeroTargetAmount()
    {
        var (context, service) = CreateSut();
        await using var _ = context;

        var result = await service.CreateAsync(new CreateGoalRequest(
            Guid.NewGuid(),
            "Emergency Fund",
            (int)GoalKind.Save,
            0m,
            null,
            null,
            null,
            null), CancellationToken.None);

        Assert.NotNull(result.Errors);
        Assert.Contains(result.Errors!, e => e.Code == (int)GoalErrorCode.InvalidTargetAmount);
    }
}
