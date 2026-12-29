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
        _ = svc.Setup(x => x.DeleteAsync(accountId, assetId, Token, It.IsAny<Guid?>())).ReturnsAsync(ApplicationResult<object?>.Success(Data: null));
        _ = svc.Setup(x => x.GetBatchAsync(accountId, It.IsAny<AssetsBatchInput>(), Token)).ReturnsAsync(ApplicationResult<List<AssetBatchItemOutput>?>.Success(Data: []));
        _ = svc.Setup(x => x.GetUsageAsync(accountId, Token)).ReturnsAsync(ApplicationResult<AssetsUsageOutput?>.Success(Data: new AssetsUsageOutput(0)));

        var attachmentId = Guid.NewGuid();
        _ = svc.Setup(x => x.UploadAttachmentAsync(accountId, assetId, It.IsAny<Stream>(), "doc.pdf", "application/pdf", 3, 1, It.IsAny<Guid>(), Token, 2))
            .ReturnsAsync(ApplicationResult<AssetAttachmentOutput?>.Success(Data: new AssetAttachmentOutput(attachmentId, 1, "doc.pdf", "application/pdf", 3, DateTime.UtcNow)));
        _ = svc.Setup(x => x.DownloadAttachmentAsync(accountId, assetId, attachmentId, Token))
            .ReturnsAsync(new AssetAttachmentDownload(new MemoryStream([1, 2, 3]), "application/pdf", "doc.pdf"));
        _ = svc.Setup(x => x.DownloadAttachmentAsync(accountId, assetId, Guid.Empty, Token))
            .ReturnsAsync((AssetAttachmentDownload?)null);
        _ = svc.Setup(x => x.DeleteAttachmentAsync(accountId, assetId, attachmentId, Token))
            .ReturnsAsync(ApplicationResult<object?>.Failure([new ErrorModel((int)AssetErrorCode.AttachmentNotFound, "missing", "attachmentId")]));
        _ = svc.Setup(x => x.ExtractAttachmentAsync(accountId, assetId, attachmentId, Token))
            .ReturnsAsync(ApplicationResult<AssetDocumentExtractionOutput?>.Success(Data: null));

        var ctrl = new AssetsController(svc.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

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

        var formFile = new FormFile(new MemoryStream([1, 2, 3]), 0, 3, "file", "doc.pdf")
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf",
        };
        (await ctrl.UploadAttachment(accountId, assetId, formFile, 1, kindVersion: 2, cancellationToken: Token)).Should().BeOfType<OkObjectResult>();
        (await ctrl.DownloadAttachment(accountId, assetId, attachmentId, Token)).Should().BeOfType<FileStreamResult>();
        (await ctrl.DownloadAttachment(accountId, assetId, Guid.Empty, Token)).Should().BeOfType<NotFoundResult>();
        (await ctrl.DeleteAttachment(accountId, assetId, attachmentId, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await ctrl.ExtractAttachment(accountId, assetId, attachmentId, Token)).Should().BeOfType<NoContentResult>();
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

        // Attachment error paths: missing attachment, size bounds, AI not configured/unavailable, forbidden
        (await service.DeleteAttachmentAsync(accountId, assetId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.ExtractAttachmentAsync(accountId, assetId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        using var empty = new MemoryStream();
        (await service.UploadAttachmentAsync(accountId, assetId, empty, "a.pdf", "application/pdf", 0, 1, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.UploadAttachmentAsync(accountId, assetId, empty, "big.pdf", "application/pdf", 11 * 1024 * 1024, 1, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.UploadAttachmentAsync(accountId, Guid.NewGuid(), pdf, "a.pdf", "application/pdf", 10, 1, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        // Re-upload to test AI NotConfigured and Unavailable
        using var pdf2 = new MemoryStream("%PDF-1.4 second"u8.ToArray());
        var uploaded2 = await service.UploadAttachmentAsync(accountId, assetId, pdf2, "p2.pdf", "application/pdf", pdf2.Length, 1, Guid.NewGuid(), Token);
        var att2 = uploaded2.Data!.Id;

        _ = extractor.Setup(x => x.IsConfigured).Returns(false);
        (await service.ExtractAttachmentAsync(accountId, assetId, att2, Token)).IsFailure.Should().BeTrue();

        _ = extractor.Setup(x => x.IsConfigured).Returns(true);
        _ = extractor.Setup(x => x.ExtractAsync(It.IsAny<byte[]>(), "application/pdf", It.IsAny<string>(), "EUR", Token))
            .ReturnsAsync(new AssetExtractionResult(AssetExtractionStatus.Unavailable, null));
        (await service.ExtractAttachmentAsync(accountId, assetId, att2, Token)).IsFailure.Should().BeTrue();

        // Forbidden access
        _ = gateway.Setup(x => x.GetAccessAsync(accountId, Token)).ReturnsAsync(new PlanningAccess(false, false, false, Guid.Empty, "EUR", null));
        (await service.UploadAttachmentAsync(accountId, assetId, pdf2, "p2.pdf", "application/pdf", 10, 1, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.DownloadAttachmentAsync(accountId, assetId, att2, Token)).Should().BeNull();
        (await service.DeleteAttachmentAsync(accountId, assetId, att2, Token)).IsFailure.Should().BeTrue();
        (await service.ExtractAttachmentAsync(accountId, assetId, att2, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task AnthropicAssetDocumentExtractor_CoversNotConfiguredSuccessImagesRefusalAndErrors()
    {
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<AnthropicAssetDocumentExtractor>.Instance;

        // 1. Not configured
        var unconfigured = new AnthropicAssetDocumentExtractor(
            Microsoft.Extensions.Options.Options.Create(new AssetAiOptions { ApiKey = "" }), logger);
        unconfigured.IsConfigured.Should().BeFalse();
        var notCfg = await unconfigured.ExtractAsync([1, 2, 3], "application/pdf", "Car", "EUR", Token);
        notCfg.Status.Should().Be(AssetExtractionStatus.NotConfigured);

        // 2. Configured — PDF success
        var extractedJson = """
            {"documentKind":"loan_proposal","institution":"Montepio Crédito","requestedAmount":10000,"totalFinancedAmount":10793.95,"totalPayableAmount":14995.68,"monthlyPayment":178.52,"installmentCount":84,"interestRateTan":10.65,"interestRateTaeg":13.7,"issueDate":"2026-02-01","estimatedEndDate":"2033-02-01","purchaseValue":null,"summaryNotes":"FIN 10K"}
            """;
        var okBody = new
        {
            id = "msg_1",
            type = "message",
            role = "assistant",
            model = "claude-sonnet-4-6",
            stop_reason = "end_turn",
            content = new[] { new { type = "text", text = extractedJson } },
            usage = new { input_tokens = 10, output_tokens = 10 },
        };

        using var okClient = new HttpClient(new StubHandler(_ => JsonResponse(okBody))) { BaseAddress = new Uri("https://api.anthropic.com") };
        var extractor = new AnthropicAssetDocumentExtractor(
            Microsoft.Extensions.Options.Options.Create(new AssetAiOptions { ApiKey = "sk-test", TimeoutSeconds = 10 }),
            logger,
            okClient);
        extractor.IsConfigured.Should().BeTrue();

        var pdfRes = await extractor.ExtractAsync("%PDF-1.4"u8.ToArray(), "application/pdf", "308 SW", "EUR", Token);
        pdfRes.Status.Should().Be(AssetExtractionStatus.Ok);
        pdfRes.Data!.Institution.Should().Be("Montepio Crédito");
        pdfRes.Data.IssueDate.Should().Be(new DateOnly(2026, 2, 1));
        pdfRes.Data.EstimatedEndDate.Should().Be(new DateOnly(2033, 2, 1));

        // 3. Image media types (png, webp, gif, jpeg)
        foreach (var mime in new[] { "image/png", "image/webp", "image/gif", "image/jpeg" })
        {
            var imgRes = await extractor.ExtractAsync([0x89, 0x50], mime, "308 SW", "EUR", Token);
            imgRes.Status.Should().Be(AssetExtractionStatus.Ok);
        }

        // 4. Refusal stop reason
        var refusalBody = new
        {
            id = "msg_2",
            type = "message",
            role = "assistant",
            model = "claude-sonnet-4-6",
            stop_reason = "refusal",
            content = Array.Empty<object>(),
            usage = new { input_tokens = 10, output_tokens = 0 },
        };
        using var refusalClient = new HttpClient(new StubHandler(_ => JsonResponse(refusalBody))) { BaseAddress = new Uri("https://api.anthropic.com") };
        var refusalExtractor = new AnthropicAssetDocumentExtractor(
            Microsoft.Extensions.Options.Options.Create(new AssetAiOptions { ApiKey = "sk-test", TimeoutSeconds = 10 }),
            logger,
            refusalClient);
        (await refusalExtractor.ExtractAsync([1], "application/pdf", "308 SW", "EUR", Token))
            .Status.Should().Be(AssetExtractionStatus.Unavailable);

        // 5. HTTP error / exception
        using var failClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("https://api.anthropic.com") };
        var failExtractor = new AnthropicAssetDocumentExtractor(
            Microsoft.Extensions.Options.Options.Create(new AssetAiOptions { ApiKey = "sk-test", TimeoutSeconds = 10 }),
            logger,
            failClient);
        (await failExtractor.ExtractAsync([1], "application/pdf", "308 SW", "EUR", Token))
            .Status.Should().Be(AssetExtractionStatus.Unavailable);
    }

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }
}
