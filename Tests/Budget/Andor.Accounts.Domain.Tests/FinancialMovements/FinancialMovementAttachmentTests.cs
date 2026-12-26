using Andor.Accounts.Domain.FinancialMovements;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class FinancialMovementAttachmentTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, -3, true)]
    [InlineData(false, 1, false)]
    [InlineData(true, 0, false)]
    public void AReceipt_RealizesOnlyAPlannedMovementThatIsDue(bool alreadyRealized, int days, bool expected)
        => FinancialMovementAttachment.ReceiptRealizes(alreadyRealized, Now.Date.AddDays(days).AddHours(12), Now).Should().Be(expected);

    [Theory]
    [InlineData("application/pdf", 1, true)]
    [InlineData("IMAGE/HEIC", FinancialMovementAttachment.MaxSizeBytes, true)]
    [InlineData("application/pdf", FinancialMovementAttachment.MaxSizeBytes + 1, false)]
    [InlineData("application/pdf", 0, false)]
    [InlineData("application/zip", 1, false)]
    [InlineData(null, 1, false)]
    public void Accepts_OnlyTheTypesAndSizesOfAnAttachment(string? contentType, long size, bool expected)
        => FinancialMovementAttachment.Accepts(contentType, size).Should().Be(expected);
}
