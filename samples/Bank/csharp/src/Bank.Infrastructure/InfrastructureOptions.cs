namespace Bank.Infrastructure;

/// <summary>How the in-memory infrastructure behaves.</summary>
public sealed class InfrastructureOptions
{
    /// <summary>A delay on every repository call, standing in for a database round trip.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.Zero;

    /// <summary>The fixed "now" of the clock; null uses the system clock.</summary>
    public DateTimeOffset? FixedNow { get; set; }
}
