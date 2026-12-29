using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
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

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    [Fact]
    public async Task Gateways_CoverSuccessErrorAndExceptionBranches()
    {
        var ct = TestContext.Current.CancellationToken;
        var accountId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var httpCtx = new DefaultHttpContext();
        httpCtx.Request.Headers.Authorization = "Bearer test-token";
        var accessor = new HttpContextAccessor { HttpContext = httpCtx };

        static HttpResponseMessage JsonResp(HttpStatusCode code, object payload) => new(code)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        var okAccClient = new HttpClient(new StubHttpHandler(req =>
        {
            req.Headers.Authorization?.Scheme.Should().Be("Bearer");
            var path = req.RequestUri!.AbsolutePath;
            if (path.Contains("planning-access"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "EUR", null, null, null) });
            }

            if (path.Contains("budget/links"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new { links = new[] { new CategoryLinkSummaryDto(Guid.NewGuid(), null, goalId, 100m, 100m) } } });
            }

            return JsonResp(HttpStatusCode.OK, new
            {
                data = new
                {
                    totalAmount = 200m,
                    movements = new[]
                    {
                        new { id = Guid.NewGuid(), description = "Deposit", value = 200m, date = DateTime.UtcNow, subCategory = new { id = Guid.NewGuid(), name = "Save" }, type = new { key = 1, name = "Spending" }, status = new { key = 1, name = "Accomplished" } },
                        new { id = Guid.NewGuid(), description = "Planned", value = 50m, date = DateTime.UtcNow, subCategory = new { id = Guid.NewGuid(), name = "Save" }, type = new { key = 1, name = "Spending" }, status = new { key = 0, name = "Expected" } }
                    }
                }
            });
        })) { BaseAddress = new Uri("http://localhost/") };

        var okAccGw = new AccountsGateway(okAccClient, accessor);
        (await okAccGw.GetPlanningAccessAsync(accountId, ct)).Should().NotBeNull();
        (await okAccGw.GetCategoryLinksAsync(accountId, ct)).Should().ContainSingle();
        (await okAccGw.GetGoalMovementsAsync(accountId, goalId, ct)).Should().ContainSingle();

        var errAccGw = new AccountsGateway(new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("http://localhost/") }, accessor);
        (await errAccGw.GetPlanningAccessAsync(accountId, ct)).Should().BeNull();
        (await errAccGw.GetCategoryLinksAsync(accountId, ct)).Should().BeNull();
        (await errAccGw.GetGoalMovementsAsync(accountId, goalId, ct)).Should().BeNull();

        var exAccGw = new AccountsGateway(new HttpClient(new StubHttpHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("http://localhost/") }, accessor);
        (await exAccGw.GetCategoryLinksAsync(accountId, ct)).Should().BeNull();
        (await exAccGw.GetGoalMovementsAsync(accountId, goalId, ct)).Should().BeNull();

        var okAssetsGw = new AssetsGateway(new HttpClient(new StubHttpHandler(_ =>
            JsonResp(HttpStatusCode.OK, new { data = new[] { new AssetSnapshotDto(assetId, "XP", 1, 1000m, 1000m, null, false) } }))) { BaseAddress = new Uri("http://localhost/") }, accessor);
        (await okAssetsGw.GetAssetsBatchAsync(accountId, [], ct)).Should().BeEmpty();
        (await okAssetsGw.GetAssetsBatchAsync(accountId, [assetId], ct)).Should().ContainKey(assetId);

        var errAssetsGw = new AssetsGateway(new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("http://localhost/") }, accessor);
        (await errAssetsGw.GetAssetsBatchAsync(accountId, [assetId], ct)).Should().BeNull();

        var exAssetsGw = new AssetsGateway(new HttpClient(new StubHttpHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("http://localhost/") }, accessor);
        (await exAssetsGw.GetAssetsBatchAsync(accountId, [assetId], ct)).Should().BeNull();
    }

    [Fact]
    public async Task GoalsService_AndDomain_CoverValidationAndErrorBranches()
    {
        var ct = TestContext.Current.CancellationToken;
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (context, service, _, storage) = CreateSut(userId);
        await using var _ = context;

        var created = await service.CreateAsync(new CreateGoalRequest(
            accountId, "Retirement", (int)GoalKind.Project, 10000m,
            new DateOnly(2030, 1, 1), null, null, null), ct);
        var goalId = created.Data!.Id;
        var missingId = Guid.NewGuid();

        // Not-found branches across appearance, notes, cover, complete, reopen
        (await service.UpdateAppearanceAsync(accountId, missingId, new UpdateGoalAppearanceRequest("#112233", null, null, null, null, false), ct)).IsFailure.Should().BeTrue();
        (await service.UpdateAppearanceAsync(accountId, goalId, new UpdateGoalAppearanceRequest("not-a-hex", null, null, null, null, false), ct)).IsFailure.Should().BeTrue();
        (await service.AddNoteAsync(accountId, missingId, userId, new CreateGoalNoteRequest("hi"), ct)).IsFailure.Should().BeTrue();
        (await service.AddNoteAsync(accountId, goalId, userId, new CreateGoalNoteRequest("   "), ct)).IsFailure.Should().BeTrue();
        (await service.DeleteNoteAsync(accountId, missingId, Guid.NewGuid(), ct)).IsFailure.Should().BeTrue();
        (await service.DeleteNoteAsync(accountId, goalId, Guid.NewGuid(), ct)).IsFailure.Should().BeTrue();
        (await service.CompleteAsync(accountId, missingId, ct)).IsFailure.Should().BeTrue();
        (await service.ReopenAsync(accountId, missingId, ct)).IsFailure.Should().BeTrue();
        (await service.DeleteCoverAsync(accountId, missingId, ct)).IsFailure.Should().BeTrue();
        (await service.DeleteCoverAsync(accountId, goalId, ct)).IsSuccess.Should().BeTrue();
        (await service.GetCoverAsync(accountId, missingId, ct)).IsFailure.Should().BeTrue();

        // Cover validation errors: unsupported content type, too large, empty
        using var ms = new MemoryStream([1, 2, 3]);
        (await service.UploadCoverAsync(accountId, missingId, ms, "image/png", 3, ct)).IsFailure.Should().BeTrue();
        (await service.UploadCoverAsync(accountId, goalId, ms, "application/pdf", 3, ct)).IsFailure.Should().BeTrue();
        (await service.UploadCoverAsync(accountId, goalId, ms, "image/png", 0, ct)).IsFailure.Should().BeTrue();
        (await service.UploadCoverAsync(accountId, goalId, ms, "image/png", 10 * 1024 * 1024, ct)).IsFailure.Should().BeTrue();

        // Upload + replace cover (exercises deleting previous cover) + delete cover when missing in storage
        using var jpg1 = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);
        (await service.UploadCoverAsync(accountId, goalId, jpg1, "image/jpeg", 4, ct)).IsSuccess.Should().BeTrue();
        using var webp = new MemoryStream([0x52, 0x49, 0x46, 0x46]);
        (await service.UploadCoverAsync(accountId, goalId, webp, "image/webp", 4, ct)).IsSuccess.Should().BeTrue();

        // Batch lookup with empty list
        (await service.BatchLookupAsync(new GoalBatchLookupRequest(accountId, []), ct)).Data.Should().BeEmpty();

        // InMemoryGoalCoverStorage missing open/delete
        (await storage.OpenReadAsync("nonexistent", ct)).Should().BeNull();
        await storage.DeleteAsync("nonexistent", ct);
    }
}
