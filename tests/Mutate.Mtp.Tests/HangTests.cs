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
        string code = Directory.CreateDirectory(Path.Combine(_root, "Gate")).FullName;
        string tests = Directory.CreateDirectory(Path.Combine(_root, "Gate.Tests")).FullName;
        const string Properties = "<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>";
        await File.WriteAllTextAsync(Path.Combine(code, "Gate.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{Properties}</PropertyGroup></Project>", token);
        await File.WriteAllTextAsync(
            Path.Combine(code, "Gate.cs"),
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
            token);
        await File.WriteAllTextAsync(
            Path.Combine(tests, "Gate.Tests.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{Properties}<OutputType>Exe</OutputType></PropertyGroup><ItemGroup><PackageReference Include=\"xunit.v3.mtp-v2\" Version=\"4.0.4\" /><ProjectReference Include=\"../Gate/Gate.csproj\" /></ItemGroup></Project>",
            token);
        await File.WriteAllTextAsync(
            Path.Combine(tests, "GateTests.cs"),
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
        await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(tests, "Gate.Tests.csproj")}\" -c Release -o \"{Path.Combine(_root, "bin")}\" -nologo -v q");
        MutationBuildResult build = await new CSharpLanguageModule().BuildAsync(
            new MutationBuildRequest(Path.Combine(code, "Gate.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All), token);
        Assert.Empty(build.Errors);
        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(_root, "bin", "Gate.Tests.dll"),
            MutatedAssemblyPath = build.ArtifactPath!,
            MutantCount = build.Mutants.Count,
            WorkingDirectory = Path.Combine(_root, "work"),
            Concurrency = 1,
        });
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
}
