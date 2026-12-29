using System.Security.Claims;
using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using Andor.Goals.RestApi;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Andor.Goals.ComponentTests;

public sealed class GoalsControllerCoverageTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class StubAccountsGateway : IAccountsGateway
    {
        public Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct)
            => Task.FromResult<PlanningAccessDto?>(new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "EUR", null, null, null));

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

    private static (GoalsContext Context, GoalsService Service, GoalsController Controller, InMemoryGoalCoverStorage Storage) CreateSut(Guid userId)
    {
        var options = new DbContextOptionsBuilder<GoalsContext>()
            .UseInMemoryDatabase($"goals-ctrl-{Guid.NewGuid():N}")
            .Options;
        var context = new GoalsContext(options);
        var repository = new GoalRepository(context);
        var storage = new InMemoryGoalCoverStorage();
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var service = new GoalsService(repository, new StubAccountsGateway(), new StubAssetsGateway(), time, storage);
        var controller = new GoalsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                        new Claim("sub", userId.ToString())
                    ], "test"))
                }
            }
        };
        return (context, service, controller, storage);
    }

    [Fact]
    public async Task Controller_CoverNotesAppearanceAndBatch_WorkEndToEnd()
    {
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (context, service, controller, storage) = CreateSut(userId);
        await using var _ = context;

        var created = await service.CreateAsync(new CreateGoalRequest(
            accountId, "Europe Trip", (int)GoalKind.Project, 5000m,
            new DateOnly(2027, 8, 1), null, null, null),
            CancellationToken.None);
        var goalId = created.Data!.Id;

        // Upload cover: null file returns BadRequest
        var badUpload = await controller.UploadCoverAsync(accountId, goalId, null, CancellationToken.None);
        badUpload.Should().BeOfType<BadRequestObjectResult>();

        // Get cover before upload returns non-FileResult error
        var missingCover = await controller.GetCoverAsync(accountId, goalId, CancellationToken.None);
        missingCover.Should().NotBeOfType<FileStreamResult>();

        // Upload valid PNG cover
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
        await using var uploadStream = new MemoryStream(pngBytes);
        IFormFile formFile = new FormFile(uploadStream, 0, pngBytes.Length, "file", "cover.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };
        var uploaded = await controller.UploadCoverAsync(accountId, goalId, formFile, CancellationToken.None);
        uploaded.Should().BeOfType<OkObjectResult>();

        // Get cover returns FileStreamResult
        var fetchedCover = await controller.GetCoverAsync(accountId, goalId, CancellationToken.None);
        var fileResult = fetchedCover.Should().BeOfType<FileStreamResult>().Subject;
        fileResult.ContentType.Should().Be("image/png");
        await fileResult.FileStream.DisposeAsync();

        // Update appearance
        var appearance = await controller.UpdateAppearanceAsync(
            accountId, goalId,
            new UpdateGoalAppearanceRequest("#112233", 2, 4, true, userId, true),
            CancellationToken.None);
        appearance.Should().BeOfType<OkObjectResult>();

        // Add & delete note
        var addedNote = await controller.AddNoteAsync(accountId, goalId, new CreateGoalNoteRequest("Book flights"), CancellationToken.None);
        addedNote.Should().BeOfType<OkObjectResult>();
        var noteId = ((dynamic)((OkObjectResult)addedNote).Value!).Data.Id;
        var deletedNote = await controller.DeleteNoteAsync(accountId, goalId, (Guid)noteId, CancellationToken.None);
        deletedNote.Should().BeOfType<OkObjectResult>();

        // Batch lookup
        var batch = await controller.BatchLookupAsync(accountId, new GoalBatchLookupRequest(accountId, [goalId]), CancellationToken.None);
        batch.Should().BeOfType<OkObjectResult>();

        // Complete, Reopen, Delete cover, Erase with cover
        (await controller.CompleteAsync(accountId, goalId, CancellationToken.None)).Should().BeOfType<OkObjectResult>();
        (await controller.ReopenAsync(accountId, goalId, CancellationToken.None)).Should().BeOfType<OkObjectResult>();
        (await controller.DeleteCoverAsync(accountId, goalId, CancellationToken.None)).Should().BeOfType<OkObjectResult>();

        // Re-upload cover and erase account via GoalsDataEraser
        await using var uploadStream2 = new MemoryStream(pngBytes);
        IFormFile formFile2 = new FormFile(uploadStream2, 0, pngBytes.Length, "file", "cover2.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        };
        await controller.UploadCoverAsync(accountId, goalId, formFile2, CancellationToken.None);
        var eraser = new GoalsDataEraser(context, storage);
        await eraser.EraseAsync(accountId, CancellationToken.None);
        (await context.Goals.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task Controller_Delete_ReturnsOk()
    {
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (context, service, controller, _) = CreateSut(userId);
        await using var _ = context;

        var created = await service.CreateAsync(new CreateGoalRequest(
            accountId, "To Delete", (int)GoalKind.Project, 1000m,
            null, null, null, null),
            CancellationToken.None);

        var deleted = await controller.DeleteAsync(accountId, created.Data!.Id, CancellationToken.None);
        deleted.Should().BeOfType<NoContentResult>();
    }
}
