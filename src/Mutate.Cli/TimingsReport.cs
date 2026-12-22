using System.Globalization;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Cli;

/// <summary>
/// The <c>--timings</c> breakdown printed at the end of a run: the wall-clock phases in order, then what the test hosts
/// did (summed over hosts), then hints on the biggest costs. Users can paste it into an issue as it is.
/// </summary>
internal static class TimingsReport
{
    /// <summary>Activities that are wall-clock phases of their own; the rest are summed over hosts.</summary>
    private static readonly HashSet<string> s_wallPhases = new(StringComparer.Ordinal) { "build tests", "reports" };

    /// <summary>Writes the breakdown.</summary>
    /// <param name="results">The build result of each mutated project.</param>
    /// <param name="testing">What the test phase did, or null when no tests ran.</param>
    /// <param name="timings">The activities the run recorded.</param>
    /// <param name="concurrency">How many hosts ran mutants at once.</param>
    /// <param name="elapsed">The whole run's time so far.</param>
    public static string Format(IReadOnlyList<MutationBuildResult> results, SchedulerResult? testing, RunTimings timings, int concurrency, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(timings);
        var text = new StringBuilder();
        text.AppendLine("Phase timings (wall clock):");
        Line(text, "build tests", timings["build tests"]?.Total);
        foreach (MutationBuildResult result in results)
        {
            string prefix = results.Count > 1 ? result.ProjectName + ":" : "";
            foreach (PhaseSample phase in result.Timings.Samples)
            {
                Line(text, prefix + phase.Name, phase.Duration);
            }
        }

        if (testing is not null)
        {
            Line(text, "coverage pass", testing.CoverageTime, string.Create(CultureInfo.InvariantCulture,
                $"{testing.Tests} tests, {timings["coverage request"]?.Count ?? 0} requests, {testing.RunOverhead.TotalMilliseconds:F0} ms fixed cost per request"));
            int hosts = testing.Concurrency > 0 ? testing.Concurrency : concurrency;
            string busy = testing.HostCpuUtilization is { } used
                ? string.Create(CultureInfo.InvariantCulture, $" (the coverage pass kept {used * 100:F0}% of {Environment.ProcessorCount} cores busy)")
                : "";
            Line(text, "mutants", testing.MutantTime, string.Create(CultureInfo.InvariantCulture,
                $"{testing.Tested} tested on {hosts} host(s){busy}, {(testing.Tested == 0 ? 0 : testing.MutantTime.TotalMilliseconds * hosts / testing.Tested):F0} ms per mutant per host"));
        }

        Line(text, "reports", timings["reports"]?.Total);
        Line(text, "total", elapsed);

        TimingEntry[] activities = [.. timings.Entries.Where(e => !s_wallPhases.Contains(e.Name))];
        if (activities.Length > 0)
        {
            text.AppendLine("Test hosts (summed over hosts running at once):");
            text.Append(RunTimings.Format(activities, "  "));
        }

        foreach (string hint in Hints(testing, timings, elapsed))
        {
            text.AppendLine("  hint: " + hint);
        }

        return text.ToString();
    }

    /// <summary>Plain-language hints on the costs that stand out.</summary>
    internal static IEnumerable<string> Hints(SchedulerResult? testing, RunTimings timings, TimeSpan elapsed)
    {
        TimeSpan mutantTotal = TimeSpan.Zero;
        foreach (TimingEntry entry in timings.Entries.Where(e => e.Name.StartsWith("mutant ", StringComparison.Ordinal) && e.Name != "mutant run"))
        {
            mutantTotal += entry.Total;
        }

        if (mutantTotal > TimeSpan.Zero)
        {
            if (timings["mutant survived"] is { } survived && survived.Total > mutantTotal * 0.5)
            {
                yield return string.Create(CultureInfo.InvariantCulture,
                    $"survivors took {Percent(survived.Total, mutantTotal)} of the mutant time ({survived.Mean.TotalMilliseconds:F0} ms each): a survivor runs every test that covers it, so slow tests that cover much of the code (integration, end-to-end) dominate. --test-filter or --mutate narrow the run; more --concurrency helps when the tests wait on I/O.");
            }

            if (timings["mutant timeout"] is { } timeout && timeout.Total > mutantTotal * 0.2)
            {
                yield return string.Create(CultureInfo.InvariantCulture,
                    $"timeouts took {Percent(timeout.Total, mutantTotal)} of the mutant time ({timeout.Count} mutants, {timeout.Mean.TotalMilliseconds:F0} ms each); with fast tests a lower --timeout-ms finds them sooner.");
            }
        }

        if (timings["host start"] is { } starts && timings["host start (fresh)"] is { } fresh && fresh.Total > starts.Total)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"{fresh.Count} mutants in static initializers each needed a fresh test host ({fresh.Mean.TotalMilliseconds:F0} ms to start) and every test.");
        }

        if (timings["build tests"] is { } build && elapsed > TimeSpan.Zero && build.Total > elapsed * 0.25)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"building the test projects took {Percent(build.Total, elapsed)} of the run.");
        }

        if (testing is { Tested: > 0 } && timings["stages skipped"] is { } skipped)
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"test stages: {skipped.Count} slower stages were left out because a faster test had killed the mutant (their tests take {Duration(skipped.Total)} at baseline, summed; --test-stages 1 turns this off).");
        }
    }

    private static string Duration(TimeSpan span) => span.TotalSeconds >= 10
        ? string.Create(CultureInfo.InvariantCulture, $"{span.TotalSeconds:F0} s")
        : string.Create(CultureInfo.InvariantCulture, $"{span.TotalMilliseconds:F0} ms");

    private static string Percent(TimeSpan part, TimeSpan whole) =>
        string.Create(CultureInfo.InvariantCulture, $"{part.TotalMilliseconds * 100 / whole.TotalMilliseconds:F0}%");

    private static void Line(StringBuilder text, string name, TimeSpan? duration, string? note = null)
    {
        if (duration is not { } d)
        {
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $"  {name,-22} {d.TotalMilliseconds,10:F0} ms");
        if (note is not null)
        {
            text.Append("   ").Append(note);
        }

        text.AppendLine();
    }
}
