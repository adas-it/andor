using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using FluentAssertions;
using Moq;
using Xunit;

namespace Andor.Accounts.ComponentTests;

/// <summary>The rules of the cleanups the jobs call: the 30 days, batch after batch, and the files of the purged movements.</summary>
public class CleanupServicesTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 15, 0, 0, DateTimeKind.Utc);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheTrash_GoesAfter30Days_InBatches_WithTheFiles()
    {
        var trash = new Mock<IMovementTrashRepository>(MockBehavior.Strict);
        var storage = new Mock<IAttachmentStorage>(MockBehavior.Strict);
        var month = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        _ = trash.SetupSequence(x => x.RemoveAsync(Now.AddDays(-30), month, 200, Token))
            .ReturnsAsync(new MovementTrashBatch(200, 201, ["a", "b"]))
            .ReturnsAsync(new MovementTrashBatch(3, 3, ["c"]));
        _ = storage.Setup(x => x.DeleteAsync(It.IsIn("a", "b", "c"), Token)).Returns(Task.CompletedTask);

        var purged = await new MovementTrashService(trash.Object, storage.Object).PurgeAsync(Now, Token);

        purged.Should().Be(204);
        storage.Verify(x => x.DeleteAsync(It.IsAny<string>(), Token), Times.Exactly(3));
    }

    [Fact]
    public async Task TheHistory_Keeps12Months()
    {
        var history = new Mock<IAccountHistoryQueries>(MockBehavior.Strict);
        _ = history.Setup(x => x.PurgeAsync(new DateTime(2025, 12, 28, 15, 0, 0, DateTimeKind.Utc), Token)).ReturnsAsync(7);

        (await new AccountHistoryRetentionService(history.Object).PurgeAsync(Now, Token)).Should().Be(7);
    }

    [Fact]
    public async Task TheReadings_GoInBatches()
    {
        var readings = new Mock<IDocumentReadingRepository>(MockBehavior.Strict);
        _ = readings.SetupSequence(x => x.DeleteExpiredAsync(Now, 200, Token)).ReturnsAsync(200).ReturnsAsync(5);

        (await new DocumentReadingsCleanupService(readings.Object).CleanAsync(Now, Token)).Should().Be(205);
    }

    [Fact]
    public async Task TheSessions_GoInBatches_AndAConflictThatStaysDoesNotLoop()
    {
        var full = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToList();
        var sessions = new Mock<IAssistantSessionRepository>(MockBehavior.Strict);
        _ = sessions.Setup(x => x.ToCleanAsync(Now, 200, Token)).ReturnsAsync(full);
        _ = sessions.SetupSequence(x => x.DeleteManyAsync(full, Token)).ReturnsAsync(200).ReturnsAsync(0);

        (await new AssistantSessionsCleanupService(sessions.Object).CleanAsync(Now, Token)).Should().Be(200);
    }
}
