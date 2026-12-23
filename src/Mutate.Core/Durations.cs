namespace MutateNet.Core;

/// <summary>What <see cref="TimeSpan"/> leaves out.</summary>
internal static class Durations
{
    /// <summary>The longer of two durations.</summary>
    public static TimeSpan Max(TimeSpan a, TimeSpan b) => TimeSpan.FromTicks(Math.Max(a.Ticks, b.Ticks));
}
