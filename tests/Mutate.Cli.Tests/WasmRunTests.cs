using MutateNet.Core;
using MutateNet.Mtp;
using MutateNet.Tree;

namespace MutateNet.Cli.Tests;

/// <summary>
/// End to end on tests/fixtures/Wasm: a C# and an F# library for net11.0 and the browser, with tests that run inside
/// WebAssembly. Skipped without Node.js.
/// </summary>
public sealed class WasmRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-wasm-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Fact]
    public async Task Tests_inside_WebAssembly_judge_the_mutants_of_both_languages()
    {
        Assert.SkipWhen(ToolPath.Find("node", null, Environment.GetEnvironmentVariable) is null, "node was not found.");
        SolutionSample.CopySample(_root, "Wasm");

        (string output, Mutant[] mutants) = await RunAsync("Meter/Meter.csproj");

        Assert.Contains("Meter: mutated for net11.0-browser; code that only net11.0 compiles has no mutants", output, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Killed, Assert.Single(mutants, m => m.OriginalText == "a + b").Status);
        Assert.Equal(MutantStatus.NoCoverage, Assert.Single(mutants, m => m.OriginalText == "a * 2").Status);
        Assert.Equal(MutantStatus.HitLimit, Assert.Single(mutants, m => m.OriginalText == "i++").Status);
        // Only the browser's code has mutants.
        Assert.Equal(MutantStatus.Killed, Assert.Single(mutants, m => m.OriginalText == "points * 3").Status);
        Assert.DoesNotContain(mutants, m => m.OriginalText == "points - 3");

        (output, mutants) = await RunAsync("MeterFSharp/MeterFSharp.fsproj");

        Assert.Contains("MeterFSharp: mutated for net11.0-browser; code that only net11.0 compiles has no mutants", output, StringComparison.Ordinal);
        Assert.Equal(MutantStatus.Killed, Assert.Single(mutants, m => m.OriginalText == "points * 3").Status);
        Assert.DoesNotContain(mutants, m => m.OriginalText == "points - 3");
    }

    private async Task<(string Output, Mutant[] Mutants)> RunAsync(string project)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        string folder = Path.Combine(_root, "out-" + Path.GetFileNameWithoutExtension(project));
        int exit = await CliApp.RunAsync(
            ["run", "--project", Path.Combine(_root, "Wasm", project), "--test-project", Path.Combine(_root, "Wasm", "Meter.Tests", "Meter.Tests.csproj"), "--output", folder, "--concurrency", "2", "--reporter", "json"],
            "mutate", output, error, TestContext.Current.CancellationToken);
        Assert.True(exit == CliApp.Success, output + error.ToString());
        await using FileStream stream = File.OpenRead(Path.Combine(folder, "mutate-report.json"));
        MutationReport report = (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
        return (output + error.ToString(), [.. report.Projects.SelectMany(p => p.Files).SelectMany(f => f.Mutants)]);
    }
}
