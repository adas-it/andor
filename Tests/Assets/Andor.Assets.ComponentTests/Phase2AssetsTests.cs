using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Assets.ComponentTests;

public sealed class Phase2AssetsTests
{
    private static AssetsContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AssetsContext>()
            .UseInMemoryDatabase($"phase2-assets-{Guid.NewGuid()}")
            .Options;
        return new AssetsContext(opts);
    }

    private static AssetsService CreateService(AssetsContext ctx, InMemoryAssetAttachmentStorage? storage = null)
    {
        var accounts = new Mock<IAccountsGateway>();
        accounts.Setup(x => x.GetAccessAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlanningAccess(true, true, true, Guid.NewGuid(), "BRL", 20));
        accounts.Setup(x => x.GetAssetMovementsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<IReadOnlyList<(Guid, DateOnly)>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, AssetMovementSummary>());
        return new AssetsService(
            new AssetRepository(ctx),
            accounts.Object,
            storage ?? new InMemoryAssetAttachmentStorage(),
            Mock.Of<IAssetDocumentExtractor>(),
            TimeProvider.System);
    }

    [Fact]
    public async Task PersonAndPet_ExcludedFromNetWorthLiquidityAndValuations()
    {
        await using var ctx = CreateContext();
        var svc = CreateService(ctx);
        var accountId = Guid.NewGuid();

        var car = await svc.CreateAsync(accountId, new AssetInput(
            "Civic", (int)AssetType.Vehicle, null, 80_000m, new DateOnly(2026, 4, 1), null,
            (int)AssetLiquidity.Illiquid, null, 90_000m, null, true, 20_000m, 1_500m, null, null,
            TemplateKey: "car", Color: "#5e35b1", CoverScene: 1, Priority: 4, IsFavorite: true,
            Details: [new AssetDetailField("Placa", "ABC-1234")]), CancellationToken.None);
        car.IsSuccess.Should().BeTrue();
        car.Data!.TemplateKey.Should().Be("car");
        car.Data.Details.Should().ContainSingle(d => d.Label == "Placa" && d.Value == "ABC-1234");

        var child = await svc.CreateAsync(accountId, new AssetInput(
            "Sofia", (int)AssetType.Person, null, 999m, new DateOnly(2026, 4, 1), null,
            (int)AssetLiquidity.Daily, null, null, null, true, 500m, null, null, null,
            TemplateKey: "child"), CancellationToken.None);
        child.IsSuccess.Should().BeTrue();
        child.Data!.CurrentValue.Should().Be(0m);
        child.Data.HasDebt.Should().BeFalse();
        child.Data.Valuations.Should().BeEmpty();

        var valAttempt = await svc.RecordValuationAsync(accountId, child.Data.Id, new AssetValuationInput(new DateOnly(2026, 4, 10), 100m), CancellationToken.None);
        valAttempt.IsSuccess.Should().BeFalse();

        var pet = await svc.CreateAsync(accountId, new AssetInput(
            "Thor", (int)AssetType.Pet, null, 0m, new DateOnly(2026, 4, 1), null,
            (int)AssetLiquidity.Illiquid, null, null, null, false, null, null, null, null,
            TemplateKey: "dog"), CancellationToken.None);
        pet.IsSuccess.Should().BeTrue();

        var list = await svc.ListAsync(accountId, false, 2026, CancellationToken.None);
        list.IsSuccess.Should().BeTrue();
        list.Data!.Items.Should().HaveCount(3);
        list.Data.TotalGross.Should().Be(80_000m);
        list.Data.TotalDebt.Should().Be(20_000m);
        list.Data.TotalNet.Should().Be(60_000m);
        list.Data.Liquidity.Daily.Should().Be(0m);
        list.Data.Liquidity.Illiquid.Should().Be(80_000m);
    }

    [Fact]
    public async Task AppearanceCoverNotesAndDeleteOutboxEvent_WorkEndToEnd()
    {
        await using var ctx = CreateContext();
        var storage = new InMemoryAssetAttachmentStorage();
        var svc = CreateService(ctx, storage);
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var created = await svc.CreateAsync(accountId, new AssetInput(
            "Casa", (int)AssetType.RealEstate, null, 500_000m, new DateOnly(2026, 4, 1), null,
            (int)AssetLiquidity.Illiquid, null, null, null, false, null, null, null, null), CancellationToken.None);
        var assetId = created.Data!.Id;

        var app = await svc.UpdateAppearanceAsync(accountId, assetId, new AssetAppearanceInput(
            Color: "#1e88e5", CoverScene: 2, Priority: 5, IsFavorite: true, ResponsibleUserId: userId), CancellationToken.None);
        app.IsSuccess.Should().BeTrue();
        app.Data!.Color.Should().Be("#1e88e5");
        app.Data.CoverScene.Should().Be(2);
        app.Data.Priority.Should().Be(5);
        app.Data.IsFavorite.Should().BeTrue();
        app.Data.ResponsibleUserId.Should().Be(userId);

        using var img = new MemoryStream([0xFF, 0xD8, 0xFF]);
        var coverUp = await svc.UploadCoverAsync(accountId, assetId, img, "image/jpeg", 3, CancellationToken.None);
        coverUp.IsSuccess.Should().BeTrue();
        coverUp.Data!.HasCover.Should().BeTrue();

        var coverDown = await svc.DownloadCoverAsync(accountId, assetId, CancellationToken.None);
        coverDown.Should().NotBeNull();
        coverDown!.ContentType.Should().Be("image/jpeg");

        var note = await svc.AddNoteAsync(accountId, assetId, userId, new AssetNoteInput(new DateOnly(2026, 4, 12), "Pintura externa"), CancellationToken.None);
        note.IsSuccess.Should().BeTrue();
        note.Data!.Text.Should().Be("Pintura externa");

        var reloaded = await svc.GetByIdAsync(accountId, assetId, 2026, CancellationToken.None);
        reloaded.Data!.AssetNotes.Should().ContainSingle(n => n.Text == "Pintura externa");

        var delNote = await svc.DeleteNoteAsync(accountId, assetId, note.Data.Id, CancellationToken.None);
        delNote.IsSuccess.Should().BeTrue();

        var delAsset = await svc.DeleteAsync(accountId, assetId, CancellationToken.None, userId);
        delAsset.IsSuccess.Should().BeTrue();

        var outbox = await ctx.OutboxMessages.ToListAsync();
        outbox.Should().ContainSingle(m => m.Type == "AssetDeletedEvent" && m.Content.Contains(assetId.ToString()));
    }
}
