using MutateNet.Core;

namespace MutateNet.Testing;

/// <summary>
/// Proves that a mutant behaves like the same edit made by hand: the edit goes into a copy of the plain project, whose
/// own tools then build and test it. The tests fail there exactly when mutate.net says killed.
/// </summary>
internal static class HandEdits
{
    /// <summary>Set to <c>all</c> to check every mutant; by default the tests check some, to stay quick.</summary>
    public const string Variable = "MUTATE_HAND_EDITS";

    /// <summary>
    /// How long a run of the plain tests may take; one that takes longer fails. mutate.net stops at the first failing
    /// test, and a later one can run into an endless loop.
    /// </summary>
    public static TimeSpan Limit { get; } = TimeSpan.FromSeconds(20);

    /// <summary>Checks the mutants with a verdict and returns the ones that differ, as text.</summary>
    /// <param name="project">The project without mutants.</param>
    /// <param name="scratch">A folder for the copies.</param>
    /// <param name="mutants">The mutants, with their verdicts.</param>
    /// <param name="every">Which part to check when not all: every n-th.</param>
    /// <param name="copies">How many to check at a time.</param>
    /// <param name="prepare">Makes a copy ready, once per copy.</param>
    /// <param name="passes">Builds and tests a copy with the project's own tools; throws <see cref="NotCompiledException"/> when it doesn't build.</param>
    /// <param name="folder">The folder in the project that the mutants' files are relative to.</param>
    /// <param name="edit">The file with a mutant's edit in it, given the file, when it is more than putting the replacement text in; or null.</param>
    public static async Task<IReadOnlyList<string>> CheckAsync(
        string project, string scratch, IEnumerable<Mutant> mutants, int every, int copies, Func<string, Task> prepare, Func<string, Task<bool>> passes, string folder = "", Func<Mutant, string, string?>? edit = null)
    {
        Mutant[] judged = [.. mutants.Where(m => m.Status is MutantStatus.Killed or MutantStatus.Survived or MutantStatus.NoCoverage)];
        Mutant[] chosen = Environment.GetEnvironmentVariable(Variable) == "all" ? judged : [.. judged.Where((_, i) => i % every == 0)];
        Assert.NotEmpty(chosen);
        var left = new System.Collections.Concurrent.ConcurrentQueue<Mutant>(chosen);
        var wrong = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await Task.WhenAll(Enumerable.Range(0, copies).Select(async n =>
        {
            string copy = Path.Combine(scratch, $"copy{n}");
            Copy(project, copy);
            await prepare(copy);
            Assert.True(await passes(copy), "the tests fail without an edit");
            while (left.TryDequeue(out Mutant? mutant))
            {
                string file = Path.Combine(copy, folder, mutant.FilePath);
                string source = await File.ReadAllTextAsync(file);
                int start = mutant.Location.SpanStart;
                Assert.Equal(mutant.OriginalText, source.Substring(start, mutant.Location.SpanLength));
                await File.WriteAllTextAsync(file, edit?.Invoke(mutant, source) ?? source[..start] + mutant.ReplacementText + source[(start + mutant.Location.SpanLength)..]);
                bool passed, killed = mutant.Status == MutantStatus.Killed;
                try
                {
                    passed = await passes(copy);
                    // Tests with a clock or random inputs of their own can go either way: a difference has to last.
                    for (int again = 0; again < 2 && passed == killed; again++)
                    {
                        passed = await passes(copy);
                    }
                }
                catch (NotCompiledException ex)
                {
                    wrong.Enqueue($"{mutant.FilePath}:{mutant.Location.StartLine} {mutant.MutatorId} {mutant.OriginalText} -> {mutant.ReplacementText}: {mutant.Status}, but by hand it doesn't compile: {ex.Message}");
                    continue;
                }
                finally
                {
                    await File.WriteAllTextAsync(file, source);
                }

                if (passed == killed)
                {
                    wrong.Enqueue($"{mutant.FilePath}:{mutant.Location.StartLine} {mutant.MutatorId} {mutant.OriginalText} -> {mutant.ReplacementText}: {mutant.Status}, but by hand the tests {(passed ? "pass" : "fail")}");
                }
            }
        }));
        return [.. wrong];
    }

    /// <summary>Gives every mutant its verdict from a runner, as a run of the tool does.</summary>
    public static async Task<CoverageResult> JudgeAsync(ITestRunner runner, IReadOnlyList<Mutant> mutants, CancellationToken cancellationToken)
    {
        CoverageResult coverage = await runner.RunCoveragePassAsync(cancellationToken);
        Assert.All(coverage.Tests, t => Assert.True(t.Passed, t.DisplayName));
        string[] all = [.. coverage.Tests.Select(t => t.TestId)];
        foreach (Mutant mutant in mutants.Where(m => m.Status == MutantStatus.Pending))
        {
            bool once = coverage.StaticMutantIds.Contains(mutant.Id) || coverage.ProcessStateMutantIds.Contains(mutant.Id);
            string[] tests = once ? all : [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(mutant.Id)).Select(t => t.TestId)];
            if (tests.Length == 0)
            {
                mutant.Status = MutantStatus.NoCoverage;
                continue;
            }

            MutantRunResult run = await runner.RunMutantAsync(mutant.Id, tests, TimeSpan.FromSeconds(30), once, 10_000, cancellationToken);
            mutant.Status = run.Status;
        }

        return coverage;
    }

    public static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string folder in Directory.GetDirectories(from).Where(d => Path.GetFileName(d) is not (".mutate" or "target" or "build" or "vendor")))
        {
            Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    /// <summary>A folder of tests/fixtures.</summary>
    public static string Fixture(string name)
    {
        for (string? folder = AppContext.BaseDirectory; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (File.Exists(Path.Combine(folder, "mutate.net.slnx")))
            {
                return Path.Combine(folder, "tests", "fixtures", name);
            }
        }

        throw new InvalidOperationException("The repository was not found.");
    }
}

/// <summary>An edit made by hand that does not build.</summary>
internal sealed class NotCompiledException(string message) : Exception(message);
