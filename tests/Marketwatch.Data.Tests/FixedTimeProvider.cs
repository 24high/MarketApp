namespace Marketwatch.Data.Tests;

/// <summary>Time provider with a fixed "now", so seeded timestamps are predictable.</summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
