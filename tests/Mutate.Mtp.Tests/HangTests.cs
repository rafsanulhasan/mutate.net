using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Mtp.Tests;

/// <summary>
/// Mutants that hang without running their own code again, so the hit limit cannot see them: the time limit ends an
/// await that never completes and a thread that waits forever.
/// </summary>
public sealed class HangTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-hang-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A host may still hold a file for a moment; the temp folder is cleaned up eventually.
        }
    }

    [Fact]
    public async Task A_mutant_that_waits_forever_ends_at_the_time_limit()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        MutationBuildResult build = await BuildAsync(
            """
            public static class Turnstile
            {
                public static async Task<int> PassAsync(bool open)
                {
                    if (open)
                    {
                        return 1;
                    }

                    await new TaskCompletionSource().Task;
                    return 0;
                }

                public static int Enter(int free)
                {
                    using var gate = new SemaphoreSlim(free + 1);
                    gate.Wait();
                    return 1;
                }

                public static int Add(int a, int b) => a + b;
            }
            """,
            """
            public class GateTests
            {
                [Xunit.Fact]
                public async Task Passes() => Xunit.Assert.Equal(1, await Turnstile.PassAsync(true));

                [Xunit.Fact]
                public void Enters() => Xunit.Assert.Equal(1, Turnstile.Enter(1));

                [Xunit.Fact]
                public void Adds() => Xunit.Assert.Equal(3, Turnstile.Add(1, 2));
            }
            """,
            token);
        await using MtpTestRunner runner = Runner(build);
        CoverageResult coverage = await runner.RunCoveragePassAsync(token);

        MutantRunResult awaits = await RunAsync("open", "false", TimeSpan.FromSeconds(3));
        MutantRunResult waits = await RunAsync("free + 1", "free - 1", TimeSpan.FromSeconds(3));
        MutantRunResult next = await RunAsync("a + b", "a - b", TimeSpan.FromSeconds(30));

        // By the clock: the hit limit was on, but neither mutant ran often.
        Assert.Equal((MutantStatus.Timeout, null), (awaits.Status, awaits.Reason));
        Assert.Equal((MutantStatus.Timeout, null), (waits.Status, waits.Reason));
        Assert.Equal(MutantStatus.Killed, next.Status);
        Assert.Equal(3, runner.HostsStarted);

        // With the hit limit alone, the safety limit still ends both, and the rest of the run goes on.
        await MutantScheduler.RunAsync(
            [.. build.Mutants],
            runner,
            new SchedulerOptions { Concurrency = 1, LoopDetection = LoopDetection.HitLimit, TimeoutBase = TimeSpan.FromSeconds(1), SafetyTimeLimit = TimeSpan.FromSeconds(6) },
            null,
            token);
        Mutant stuck = build.Mutants.First(m => m.OriginalText == "open" && m.ReplacementText == "false");
        Assert.Equal(MutantStatus.Timeout, stuck.Status);
        Assert.Contains("6000 ms", stuck.StatusReason, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Timeout, build.Mutants.First(m => m.OriginalText == "free + 1" && m.ReplacementText == "free - 1").Status);
        Assert.Equal(MutantStatus.Killed, build.Mutants.First(m => m.OriginalText == "a + b" && m.ReplacementText == "a - b").Status);

        Task<MutantRunResult> RunAsync(string original, string replacement, TimeSpan timeout)
        {
            int id = build.Mutants.First(m => m.OriginalText == original && m.ReplacementText == replacement).Id;
            return runner.RunMutantAsync(id, [.. coverage.Tests.Where(t => t.CoveredMutantIds.Contains(id)).Select(t => t.TestId)], timeout, freshHost: false, hitLimit: 1000, token);
        }
    }

    [Fact]
    public async Task The_second_look_tells_a_longer_loop_from_an_endless_one()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        MutationBuildResult build = await BuildAsync(
            """
            public static class Loops
            {
                // 10 passes; with n / 20 it takes 4,000, and gives the same answer.
                public static bool Reaches(int end, int n)
                {
                    for (int i = 0; i < end; i += n * 20)
                    {
                    }

                    return true;
                }

                public static int Empty(int left)
                {
                    while (left > 0)
                    {
                        left--;
                    }

                    return left;
                }

                // It catches what the hit limit throws, and goes on.
                public static int Retry(int tries)
                {
                    while (tries > 0)
                    {
                        try
                        {
                            tries -= 1;
                        }
                        catch (Exception)
                        {
                        }
                    }

                    return tries;
                }

                public static int Depth(int n) => n == 0 ? 0 : 1 + Depth(n - 1);
            }
            """,
            """
            public class LoopTests
            {
                [Xunit.Fact]
                public void Reaches() => Xunit.Assert.True(Loops.Reaches(4000, 20));

                [Xunit.Fact]
                public void Empties() => Xunit.Assert.Equal(0, Loops.Empty(3));

                [Xunit.Fact]
                public void Retries() => Xunit.Assert.Equal(0, Loops.Retry(3));

                [Xunit.Fact]
                public void Is_as_deep_as_asked() => Xunit.Assert.Equal(5, Loops.Depth(5));
            }
            """,
            token);
        await using MtpTestRunner runner = Runner(build);

        SchedulerResult result = await MutantScheduler.RunAsync([.. build.Mutants], runner, new SchedulerOptions { Concurrency = 1, TimeoutBase = TimeSpan.FromSeconds(2) }, null, token);

        Mutant Of(string original, string replacement) => build.Mutants.Single(m => m.OriginalText == original && m.ReplacementText == replacement);
        Mutant longer = Of("n * 20", "n / 20"), endless = Of("left--", "left++"), stubborn = Of("tries -= 1", "tries += 1"), deep = Of("n - 1", "n + 1");
        Assert.Multiple(
            () => (longer.Status, longer.StoppedBy).ShouldBe((MutantStatus.Survived, null), longer.StatusReason),
            () => longer.StatusReason.ShouldStartWith("A limit stopped it at first, but with higher limits every test passed. Hit limit"),
            () => (endless.Status, endless.StoppedBy).ShouldBe((MutantStatus.HitLimit, "hit limit"), endless.StatusReason),
            () => stubborn.Status.ShouldBe(MutantStatus.HitLimit, stubborn.StatusReason),
            () => (deep.Status, deep.StoppedBy).ShouldBe((MutantStatus.HitLimit, "hit limit"), deep.StatusReason),
            () => build.Mutants.ShouldNotContain(m => m.Status == MutantStatus.Unconfirmed),
            () => result.SecondLook!.Survived.ShouldBeGreaterThan(0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Guards_stop_endless_loops_and_recursion_that_no_mutant_is_in(bool guarded)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        MutationBuildResult build = await BuildAsync(
            """
            public static class Walk
            {
                public static int Step(int a, int b) => a - b;

                public static int StepDown(int a, int b) => a - b;

                public static int Loop(int left)
                {
                    int step = Step(-1, 1);
                    while (left > 0)
                    {
                        left += step;
                    }

                    return left;
                }

                public static int Recurse(int left) => Deeper(left, StepDown(-1, 1));

                // Optimized, the last call becomes a jump, and the stack never fills.
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
                private static int Deeper(int left, int step)
                {
                    left += step;
                    return left <= 0 ? left : Deeper(left, step);
                }
            }
            """,
            """
            public class WalkTests
            {
                [Xunit.Fact]
                public void Loops() => Xunit.Assert.Equal(0, Walk.Loop(4));

                [Xunit.Fact]
                public void Recurses() => Xunit.Assert.Equal(0, Walk.Recurse(4));
            }
            """,
            token,
            new MutationFilter { ExcludeMutators = ["assign.*", "rel.*", "conditional.*", "block.*", "statement.*", "literal.*", "unary.*"] });
        await using MtpTestRunner runner = Runner(build, guarded ? new LoopGuards(build.Mutants.Count) : null);

        await MutantScheduler.RunAsync([.. build.Mutants], runner, new SchedulerOptions { Concurrency = 1, TimeoutBase = TimeSpan.FromSeconds(2) }, null, token);

        // -1 + 1: neither gets any further.
        Mutant[] stuck = [.. build.Mutants.Where(m => m.OriginalText == "a - b" && m.ReplacementText == "a + b").OrderBy(m => m.Id)];
        Assert.Multiple(
            () => build.Mutants.ShouldAllBe(m => m.OriginalText.Contains("a - b") || m.OriginalText.Contains('1'), "another mutant would count in the loop"),
            () => stuck.Select(m => (m.Status, m.StoppedBy)).ShouldBe(guarded
                ? [(MutantStatus.HitLimit, "loop guard"), (MutantStatus.HitLimit, "recursion")]
                // The stack overflows and ends the process. On a busy machine that can take longer than the time limit; the second look then finds another reason.
                : [(MutantStatus.Timeout, "time limit"), stuck[1].Status == MutantStatus.Unconfirmed ? (MutantStatus.Unconfirmed, stuck[1].StoppedBy) : (MutantStatus.HitLimit, "recursion")],
                string.Join(" | ", stuck.Select(m => m.StatusReason))));
    }

    private async Task<MutationBuildResult> BuildAsync(string source, string testSource, CancellationToken token, MutationFilter? filter = null)
    {
        string code = Directory.CreateDirectory(Path.Combine(_root, "Gate")).FullName;
        string tests = Directory.CreateDirectory(Path.Combine(_root, "Gate.Tests")).FullName;
        const string Properties = "<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>";
        await File.WriteAllTextAsync(Path.Combine(code, "Gate.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{Properties}</PropertyGroup></Project>", token);
        await File.WriteAllTextAsync(Path.Combine(code, "Gate.cs"), source, token);
        await File.WriteAllTextAsync(
            Path.Combine(tests, "Gate.Tests.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{Properties}<OutputType>Exe</OutputType></PropertyGroup><ItemGroup><PackageReference Include=\"xunit.v3.mtp-v2\" Version=\"4.0.4\" /><ProjectReference Include=\"../Gate/Gate.csproj\" /></ItemGroup></Project>",
            token);
        await File.WriteAllTextAsync(Path.Combine(tests, "GateTests.cs"), testSource, token);
        await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(tests, "Gate.Tests.csproj")}\" -c Release -o \"{Path.Combine(_root, "bin")}\" -nologo -v q");
        MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(code, "Gate.csproj"), Path.Combine(_root, "mutated"), filter ?? MutationFilter.All), token);
        Assert.Empty(build.Errors);
        return build;
    }

    private MtpTestRunner Runner(MutationBuildResult build, LoopGuards? guards = null) => new(new MtpTestRunnerOptions
    {
        TestApplicationPath = Path.Combine(_root, "bin", "Gate.Tests.dll"),
        MutatedAssemblyPath = build.ArtifactPath!,
        MutantCount = build.Mutants.Count,
        Guards = guards,
        WorkingDirectory = Path.Combine(_root, "work"),
        Concurrency = 1,
    });
}
