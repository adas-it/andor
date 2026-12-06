namespace Andor.Communications.ComponentTests.Application;

/// <summary>A clock the test sets, so delivery timestamps are deterministic.</summary>
internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
