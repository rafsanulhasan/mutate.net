namespace MutateNet.Core;

/// <summary>
/// Puts the tests that are likely to kill a mutant first. The order never decides a verdict: a mutant survives only
/// after every one of its tests passed. It decides how many tests run before a kill.
/// </summary>
/// <param name="overhead">The fixed cost of one run request.</param>
internal sealed class TestOrder(TimeSpan overhead)
{
    /// <summary>At most this many tests that killed other mutants of the file go first.</summary>
    internal const int MaxFirst = 3;

    /// <summary>
    /// A mutant that needs a fresh process runs up to every test of the suite, and nobody knows how long its kill will
    /// take: this share of its tests' time stands in for that.
    /// </summary>
    private const int FreshShare = 4;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, FileKills> _files = new(StringComparer.Ordinal);

    private sealed class FileKills
    {
        public int Count { get; set; }

        public TimeSpan Time { get; set; }

        public Dictionary<string, int> ByTest { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// For the mutants that run every test: the tests that reach other mutants of the same file, by file. Mutants that
    /// <paramref name="oncePerProcess"/> names say nothing, since chance decides which test reaches them, and neither
    /// does one that more than half of the tests reach.
    /// </summary>
    public static Func<string, IReadOnlySet<string>> TestsNear(
        IReadOnlyList<Mutant> mutants, IReadOnlyDictionary<int, List<TestCoverage>> covering, int tests, Func<Mutant, bool> oncePerProcess)
    {
        ILookup<string, Mutant>? byFile = null;
        var near = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        return file =>
        {
            byFile ??= mutants.ToLookup(m => m.FilePath, StringComparer.Ordinal);
            if (!near.TryGetValue(file, out IReadOnlySet<string>? found))
            {
                near[file] = found = byFile[file]
                    .Where(m => !oncePerProcess(m))
                    .Select(m => covering.GetValueOrDefault(m.Id) ?? [])
                    .Where(c => c.Count * 2 <= tests)
                    .SelectMany(c => c, (_, test) => test.TestId)
                    .ToHashSet(StringComparer.Ordinal);
            }

            return found;
        };
    }

    /// <summary>Remembers a kill for the mutants of the same file that are tested later.</summary>
    /// <param name="filePath">The mutant's file.</param>
    /// <param name="testId">The test that killed it.</param>
    /// <param name="time">How long the mutant's tests ran.</param>
    public void Killed(string filePath, string testId, TimeSpan time)
    {
        lock (_lock)
        {
            if (!_files.TryGetValue(filePath, out FileKills? file))
            {
                _files[filePath] = file = new FileKills();
            }

            file.Count++;
            file.Time += time;
            file.ByTest[testId] = file.ByTest.GetValueOrDefault(testId) + 1;
        }
    }

    /// <summary>
    /// The job with a stage of likely killers in front: <paramref name="killer"/>, the test that killed this mutant before when
    /// that verdict is in doubt, or else tests that killed other mutants of the file. A job that already starts with
    /// them, or has only one stage's worth of tests, stays as it is.
    /// </summary>
    public MutantScheduler.Job Arrange(MutantScheduler.Job job, string? killer)
    {
        HashSet<string> first = killer is not null ? [killer] : LikelyKillers(job);
        TestCoverage[] front = [.. job.Covering.Where(t => first.Contains(t.TestId))];
        if (front.Length == 0 || front.Length == job.Covering.Count)
        {
            return job;
        }

        var stages = new List<int> { front.Length };
        int moved = 0;
        int next = 0;
        foreach (int end in job.Stages)
        {
            for (; next < end; next++)
            {
                moved += first.Contains(job.TestIds[next]) ? 1 : 0;
            }

            // The front holds all of them, so the tests that are left move back by those still to come.
            int shifted = end + front.Length - moved;
            if (shifted > stages[^1])
            {
                stages.Add(shifted);
            }
        }

        TestCoverage[] covering = [.. front, .. job.Covering.Where(t => !first.Contains(t.TestId))];
        return job with { TestIds = [.. covering.Select(t => t.TestId)], Covering = covering, Stages = stages };
    }

    /// <summary>
    /// The tests that killed most mutants of the job's file, each only when the share it kills is worth its own time: a slow
    /// test that kills now and then would cost more, in front of the fast ones, than it saves.
    /// </summary>
    private HashSet<string> LikelyKillers(MutantScheduler.Job job)
    {
        // With one stage the runner measures no overhead, or stages are off.
        if (job.Stages.Count < 2)
        {
            return [];
        }

        lock (_lock)
        {
            if (!_files.TryGetValue(job.Mutant.FilePath, out FileKills? file))
            {
                return [];
            }

            TimeSpan usual = job.FreshHost ? job.BaselineTime / FreshShare : file.Time / file.Count;
            // In a warm process the first stage is as good as free, so what is in it stays there.
            return [.. job.Covering.Skip(job.FreshHost ? 0 : job.Stages[0])
                .Select(t => (t.TestId, t.Duration, Kills: file.ByTest.GetValueOrDefault(t.TestId)))
                .Where(t => t.Kills > 0 && t.Duration + overhead < usual * ((double)t.Kills / file.Count))
                .OrderByDescending(t => t.Kills)
                .ThenBy(t => t.Duration)
                .ThenBy(t => t.TestId, StringComparer.Ordinal)
                .Take(MaxFirst)
                .Select(t => t.TestId)];
        }
    }
}
