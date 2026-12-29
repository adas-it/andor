using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Assets.ComponentTests;

public sealed class Phase0FixesTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    private static AssetsContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AssetsContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AssetsContext(options);
    }

    [Fact]
    public void B02_AssetUpdate_ChangesCurrentValueWithoutValueDateChange_UpdatesValueDateToToday()
    {
        var createdAt = new DateTime(2026, 1, 10, 10, 0, 0, DateTimeKind.Utc);
        var updatedAt = new DateTime(2026, 5, 15, 14, 0, 0, DateTimeKind.Utc);
        var initial = new AssetDetails(
            "ETF", AssetType.Investment, null, 1000m, new DateOnly(2026, 1, 10),
            null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null);
        var (_, asset) = Asset.Create(Guid.NewGuid(), initial, createdAt);

        var updated = initial with { CurrentValue = 1500m }; // ValueDate unchanged
        var result = asset!.Update(updated, updatedAt);

        result.IsSuccess.Should().BeTrue();
        asset.CurrentValue.Should().Be(1500m);
        asset.ValueDate.Should().Be(new DateOnly(2026, 5, 15));
    }

    [Fact]
    public async Task B09_UploadAttachment_SwapsInsuranceAndInvoiceWhenLegacy_AndPreservesWhenKindVersion2()
    {
        await using var ctx = CreateContext();
        var storage = new InMemoryAssetAttachmentStorage();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var accounts = new Mock<IAccountsGateway>();
        accounts.Setup(x => x.GetAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccess(true, true, true, userId, "EUR", 10));
        accounts.Setup(x => x.GetAssetMovementsAsync(accountId, It.IsAny<int>(), It.IsAny<IReadOnlyList<(Guid, DateOnly)>>(), Token))
            .ReturnsAsync(new Dictionary<Guid, AssetMovementSummary>());

        var service = new AssetsService(
            new AssetRepository(ctx),
            accounts.Object,
            storage,
            Mock.Of<IAssetDocumentExtractor>(),
            TimeProvider.System);

        var created = await service.CreateAsync(accountId, new AssetInput(
            "Car", (int)AssetType.Vehicle, null, 20000m, new DateOnly(2026, 5, 1),
            null, (int)AssetLiquidity.Illiquid, null, null, null, false, null, null, null, null), Token);
        var assetId = created.Data!.Id;

        // Legacy client (kindVersion null) sends 3 (old Insurance) -> stored as 4 (Invoice)
        var legacyUpload = await service.UploadAttachmentAsync(
            accountId, assetId, new MemoryStream([1, 2, 3]), "a.pdf", "application/pdf", 3,
            kind: 3, userId, Token, kindVersion: null);
        legacyUpload.IsSuccess.Should().BeTrue();
        legacyUpload.Data!.Kind.Should().Be((int)AssetAttachmentKind.Invoice);

        // V2 client (kindVersion 2) sends 3 (Insurance) -> stored as 3 (Insurance)
        var v2Upload = await service.UploadAttachmentAsync(
            accountId, assetId, new MemoryStream([4, 5, 6]), "b.pdf", "application/pdf", 3,
            kind: 3, userId, Token, kindVersion: 2);
        v2Upload.IsSuccess.Should().BeTrue();
        v2Upload.Data!.Kind.Should().Be((int)AssetAttachmentKind.Insurance);
    }

    [Fact]
    public async Task B11_AssetsDataEraser_DeletesAssetsValuationsAttachmentsAndBlobs_AndIsIdempotent()
    {
        await using var ctx = CreateContext();
        var storage = new InMemoryAssetAttachmentStorage();
        var accountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();

        var (_, asset) = Asset.Create(
            accountId,
            new AssetDetails("Fund", AssetType.Investment, null, 500m, new DateOnly(2026, 1, 1),
                null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null),
            DateTime.UtcNow);
        var blobName = $"assets/{accountId}/{asset!.Id}/file.pdf";
        await storage.UploadAsync(blobName, new MemoryStream([9, 8, 7]), "application/pdf", Token);
        var attachment = AssetAttachment.Create(
            Guid.NewGuid(), asset.Id, accountId, AssetAttachmentKind.Other, "file.pdf", "application/pdf", 3, blobName, Guid.NewGuid(), DateTime.UtcNow);

        var (_, otherAsset) = Asset.Create(
            otherAccountId,
            new AssetDetails("Other", AssetType.Investment, null, 100m, new DateOnly(2026, 1, 1),
                null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null),
            DateTime.UtcNow);

        ctx.Assets.AddRange(asset, otherAsset!);
        ctx.AssetAttachments.Add(attachment);
        await ctx.SaveChangesAsync(Token);

        var eraser = new AssetsDataEraser(ctx, storage);
        await eraser.EraseAsync(accountId, Token);
        // Repeating must succeed without error
        await eraser.EraseAsync(accountId, Token);

        (await ctx.Assets.Where(x => x.AccountId == accountId).CountAsync(Token)).Should().Be(0);
        (await ctx.AssetAttachments.Where(x => x.AccountId == accountId).CountAsync(Token)).Should().Be(0);
        (await ctx.Assets.Where(x => x.AccountId == otherAccountId).CountAsync(Token)).Should().Be(1);
        (await storage.OpenReadAsync(blobName, Token)).Should().BeNull();
    }
}
