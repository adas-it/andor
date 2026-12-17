using System.Net;
using System.Net.Http.Json;
using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using Andor.Assets.RestApi;
using Andor.Foundation.Contracts.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Assets.ComponentTests;

public class AssetsFullCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static AssetsContext CreateContext(string dbName)
        => new(new DbContextOptionsBuilder<AssetsContext>().UseInMemoryDatabase(dbName).Options);

    private static AssetInput ValidInput(string name = "Apartment", int liquidity = (int)AssetLiquidity.Illiquid, bool hasDebt = true)
        => new(
            Name: name,
            Type: (int)AssetType.RealEstate,
            Subtype: "Residential",
            CurrentValue: 500_000m,
            ValueDate: new DateOnly(2026, 1, 1),
            MonthlyReturnRate: 0.5m,
            Liquidity: liquidity,
            Institution: "Bank",
            PurchaseValue: 400_000m,
            PurchaseDate: new DateOnly(2022, 1, 1),
            HasDebt: hasDebt,
            DebtBalance: hasDebt ? 100_000m : null,
            DebtMonthlyPayment: hasDebt ? 2_500m : null,
            DebtEndDate: hasDebt ? new DateOnly(2035, 1, 1) : null,
            Notes: "Home");

    [Fact]
    public async Task AssetsService_FullLifecycle_AndEdgeCases()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var fullAccess = new PlanningAccess(true, true, true, Guid.NewGuid(), "BRL", 10);
        var viewOnly = new PlanningAccess(true, true, false, Guid.NewGuid(), "BRL", 10);
        var denied = new PlanningAccess(false, false, false, Guid.Empty, "BRL", null);

        var gateway = new Mock<IAccountsGateway>();
        _ = gateway.Setup(x => x.GetAccessAsync(accountId, Token)).ReturnsAsync(fullAccess);
        _ = gateway.Setup(x => x.GetAssetMovementsAsync(accountId, It.IsAny<int>(), It.IsAny<IReadOnlyList<(Guid, DateOnly)>>(), Token))
            .ReturnsAsync((Guid _, int _, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> items, CancellationToken _) =>
                items.ToDictionary(i => i.AssetId, i => new AssetMovementSummary(i.AssetId, 5_000m, 12_000m, 3)));

        var storage = new InMemoryAssetAttachmentStorage();
        var extractor = new Mock<IAssetDocumentExtractor>();
        _ = extractor.Setup(x => x.IsConfigured).Returns(false);

        var service = new AssetsService(new AssetRepository(CreateContext(db)), gateway.Object, storage, extractor.Object, TimeProvider.System);

        // Create
        var created = await service.CreateAsync(accountId, ValidInput(), Token);
        created.IsSuccess.Should().BeTrue();
        var assetId = created.Data!.Id;

        // Invalid create (empty name)
        var invalidCreate = await service.CreateAsync(accountId, ValidInput(name: "  "), Token);
        invalidCreate.IsFailure.Should().BeTrue();

        // GetById + not found
        (await service.GetByIdAsync(accountId, assetId, 2026, Token)).IsSuccess.Should().BeTrue();
        (await service.GetByIdAsync(accountId, Guid.NewGuid(), 2026, Token)).IsFailure.Should().BeTrue();

        // List (active + includeArchived)
        var list = await service.ListAsync(accountId, false, 2026, Token);
        list.IsSuccess.Should().BeTrue();
        list.Data!.Items.Should().ContainSingle();
        list.Data.TotalNet.Should().Be(400_000m);

        // Update + invalid update + not found
        (await service.UpdateAsync(accountId, assetId, ValidInput(name: "Updated", liquidity: (int)AssetLiquidity.Daily, hasDebt: false), Token)).IsSuccess.Should().BeTrue();
        (await service.UpdateAsync(accountId, assetId, ValidInput(name: ""), Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(accountId, Guid.NewGuid(), ValidInput(), Token)).IsFailure.Should().BeTrue();

        // Valuation + invalid valuation + not found
        (await service.RecordValuationAsync(accountId, assetId, new AssetValuationInput(new DateOnly(2026, 6, 1), 520_000m), Token)).IsSuccess.Should().BeTrue();
        (await service.RecordValuationAsync(accountId, assetId, new AssetValuationInput(new DateOnly(2026, 6, 1), -10m), Token)).IsFailure.Should().BeTrue();
        (await service.RecordValuationAsync(accountId, Guid.NewGuid(), new AssetValuationInput(new DateOnly(2026, 6, 1), 10m), Token)).IsFailure.Should().BeTrue();

        // Archive + Unarchive + not found
        (await service.ArchiveAsync(accountId, assetId, Token)).Data!.Archived.Should().BeTrue();
        (await service.ArchiveAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.ListAsync(accountId, true, 2026, Token)).Data!.Items.Should().ContainSingle();
        (await service.UnarchiveAsync(accountId, assetId, Token)).Data!.Archived.Should().BeFalse();
        (await service.UnarchiveAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        // Batch + empty batch + Usage
        var batch = await service.GetBatchAsync(accountId, new AssetsBatchInput([assetId]), Token);
        batch.Data.Should().ContainSingle();
        (await service.GetBatchAsync(accountId, new AssetsBatchInput([]), Token)).Data.Should().BeEmpty();
        (await service.GetUsageAsync(accountId, Token)).Data!.ActiveCount.Should().Be(1);

        // Delete + not found
        (await service.DeleteAsync(accountId, assetId, Token)).IsSuccess.Should().BeTrue();
        (await service.DeleteAsync(accountId, assetId, Token)).IsFailure.Should().BeTrue();

        // Forbidden paths
        _ = gateway.Setup(x => x.GetAccessAsync(accountId, Token)).ReturnsAsync(denied);
        (await service.ListAsync(accountId, false, null, Token)).IsFailure.Should().BeTrue();
        (await service.GetByIdAsync(accountId, assetId, null, Token)).IsFailure.Should().BeTrue();
        (await service.GetBatchAsync(accountId, new AssetsBatchInput([assetId]), Token)).IsFailure.Should().BeTrue();
        (await service.GetUsageAsync(accountId, Token)).IsFailure.Should().BeTrue();

        _ = gateway.Setup(x => x.GetAccessAsync(accountId, Token)).ReturnsAsync(viewOnly);
        (await service.CreateAsync(accountId, ValidInput(), Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(accountId, assetId, ValidInput(), Token)).IsFailure.Should().BeTrue();
        (await service.RecordValuationAsync(accountId, assetId, new AssetValuationInput(new DateOnly(2026, 1, 1), 1m), Token)).IsFailure.Should().BeTrue();
        (await service.ArchiveAsync(accountId, assetId, Token)).IsFailure.Should().BeTrue();
        (await service.UnarchiveAsync(accountId, assetId, Token)).IsFailure.Should().BeTrue();
        (await service.DeleteAsync(accountId, assetId, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task AccountsGateway_CoversCachingSuccessFailureAndExceptions()
    {
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer test-token";
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var callCount = 0;
        var handler = new StubHandler(req =>
        {
            callCount++;
            if (req.RequestUri!.AbsolutePath.EndsWith("planning-access"))
            {
                return JsonResponse(new { data = new { isMember = true, canView = true, canEdit = true, billingOwnerId = Guid.NewGuid(), currency = "BRL", assetsMax = 5 } });
            }

            return JsonResponse(new { data = new[] { new { assetId, sumSinceValueDate = 100m, yearTotal = 200m, movementCount = 2 } } });
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://accounts.local/") };
        var gw = new AccountsGateway(client, accessor, NullLogger<AccountsGateway>.Instance);

        var access1 = await gw.GetAccessAsync(accountId, Token);
        var access2 = await gw.GetAccessAsync(accountId, Token);
        access1.IsMember.Should().BeTrue();
        access2.AssetsMax.Should().Be(5);
        callCount.Should().Be(1); // cached

        (await gw.GetAssetMovementsAsync(accountId, 2026, [], Token)).Should().BeEmpty();
        var summaries = await gw.GetAssetMovementsAsync(accountId, 2026, [(assetId, new DateOnly(2026, 1, 1))], Token);
        summaries[assetId].YearTotal.Should().Be(200m);

        // Error status & exception paths
        var errClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("https://accounts.local/") };
        var errGw = new AccountsGateway(errClient, accessor, NullLogger<AccountsGateway>.Instance);
        (await errGw.GetAccessAsync(accountId, Token)).IsMember.Should().BeFalse();

        var throwClient = new HttpClient(new StubHandler(_ => throw new HttpRequestException("boom"))) { BaseAddress = new Uri("https://accounts.local/") };
        var throwGw = new AccountsGateway(throwClient, accessor, NullLogger<AccountsGateway>.Instance);
        (await throwGw.GetAccessAsync(accountId, Token)).IsMember.Should().BeFalse();
    }

    [Fact]
    public async Task AssetsController_CoversAllEndpointsAndErrorStatusCodes()
    {
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var svc = new Mock<IAssetsService>();

        _ = svc.Setup(x => x.ListAsync(accountId, false, null, Token))
            .ReturnsAsync(ApplicationResult<AssetsListOutput?>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "no", "accountId")]));
        _ = svc.Setup(x => x.GetByIdAsync(accountId, assetId, null, Token))
            .ReturnsAsync(ApplicationResult<AssetOutput?>.Failure([new ErrorModel((int)AssetErrorCode.AssetNotFound, "missing", "assetId")]));
        _ = svc.Setup(x => x.CreateAsync(accountId, It.IsAny<AssetInput>(), Token)).ReturnsAsync(ApplicationResult<AssetOutput?>.Success(Data: null));
        _ = svc.Setup(x => x.UpdateAsync(accountId, assetId, It.IsAny<AssetInput>(), Token)).ReturnsAsync(ApplicationResult<AssetOutput?>.Success(Data: null));
        _ = svc.Setup(x => x.RecordValuationAsync(accountId, assetId, It.IsAny<AssetValuationInput>(), Token)).ReturnsAsync(ApplicationResult<AssetOutput?>.Success(Data: null));
        _ = svc.Setup(x => x.ArchiveAsync(accountId, assetId, Token)).ReturnsAsync(ApplicationResult<AssetOutput?>.Success(Data: null));
        _ = svc.Setup(x => x.UnarchiveAsync(accountId, assetId, Token)).ReturnsAsync(ApplicationResult<AssetOutput?>.Success(Data: null));
        _ = svc.Setup(x => x.DeleteAsync(accountId, assetId, Token)).ReturnsAsync(ApplicationResult<object?>.Success(Data: null));
        _ = svc.Setup(x => x.GetBatchAsync(accountId, It.IsAny<AssetsBatchInput>(), Token)).ReturnsAsync(ApplicationResult<List<AssetBatchItemOutput>?>.Success(Data: []));
        _ = svc.Setup(x => x.GetUsageAsync(accountId, Token)).ReturnsAsync(ApplicationResult<AssetsUsageOutput?>.Success(Data: new AssetsUsageOutput(0)));

        var ctrl = new AssetsController(svc.Object);

        ((ObjectResult)await ctrl.List(accountId, false, null, Token)).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await ctrl.GetById(accountId, assetId, null, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await ctrl.Create(accountId, ValidInput(), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.Update(accountId, assetId, ValidInput(), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.RecordValuation(accountId, assetId, new AssetValuationInput(new DateOnly(2026, 1, 1), 10m), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.Archive(accountId, assetId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.Unarchive(accountId, assetId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.Delete(accountId, assetId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.Batch(accountId, new AssetsBatchInput([]), Token)).Should().BeOfType<OkObjectResult>();
        (await ctrl.Usage(accountId, Token)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task AssetsService_AttachmentUploadDownloadExtractDelete_Lifecycle()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var fullAccess = new PlanningAccess(true, true, true, Guid.NewGuid(), "EUR", 10);

        var gateway = new Mock<IAccountsGateway>();
        _ = gateway.Setup(x => x.GetAccessAsync(accountId, Token)).ReturnsAsync(fullAccess);
        _ = gateway.Setup(x => x.GetAssetMovementsAsync(accountId, It.IsAny<int>(), It.IsAny<IReadOnlyList<(Guid, DateOnly)>>(), Token))
            .ReturnsAsync(new Dictionary<Guid, AssetMovementSummary>());

        var storage = new InMemoryAssetAttachmentStorage();
        var extractor = new Mock<IAssetDocumentExtractor>();
        _ = extractor.Setup(x => x.IsConfigured).Returns(true);
        _ = extractor.Setup(x => x.ExtractAsync(It.IsAny<byte[]>(), "application/pdf", It.IsAny<string>(), "EUR", Token))
            .ReturnsAsync(new AssetExtractionResult(
                AssetExtractionStatus.Ok,
                new AssetDocumentExtractionOutput(
                    "loan_proposal", "Montepio Crédito", 10_000m, 10_793.95m, 14_995.68m,
                    178.52m, 84, 10.65m, 13.7m, new DateOnly(2026, 2, 1), new DateOnly(2033, 2, 1), null, "FIN 10K")));

        var service = new AssetsService(new AssetRepository(CreateContext(db)), gateway.Object, storage, extractor.Object, TimeProvider.System);
        var created = await service.CreateAsync(accountId, ValidInput("308 SW"), Token);
        var assetId = created.Data!.Id;

        using var pdf = new MemoryStream("%PDF-1.4 sample"u8.ToArray());
        var uploaded = await service.UploadAttachmentAsync(
            accountId, assetId, pdf, "proposta.pdf", "application/pdf", pdf.Length, (int)AssetAttachmentKind.Proposal, Guid.NewGuid(), Token);
        uploaded.IsSuccess.Should().BeTrue();
        var attachmentId = uploaded.Data!.Id;

        // Invalid content type rejected
        using var txt = new MemoryStream("hello"u8.ToArray());
        (await service.UploadAttachmentAsync(
            accountId, assetId, txt, "bad.txt", "text/plain", txt.Length, (int)AssetAttachmentKind.Other, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        // Download
        var download = await service.DownloadAttachmentAsync(accountId, assetId, attachmentId, Token);
        download.Should().NotBeNull();
        download!.FileName.Should().Be("proposta.pdf");
        await download.Content.DisposeAsync();

        // Extract
        var extracted = await service.ExtractAttachmentAsync(accountId, assetId, attachmentId, Token);
        extracted.IsSuccess.Should().BeTrue();
        extracted.Data!.Institution.Should().Be("Montepio Crédito");
        extracted.Data.TotalFinancedAmount.Should().Be(10_793.95m);

        // Delete
        (await service.DeleteAttachmentAsync(accountId, assetId, attachmentId, Token)).IsSuccess.Should().BeTrue();
        (await service.DownloadAttachmentAsync(accountId, assetId, attachmentId, Token)).Should().BeNull();
    }

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }
}
