using System.Diagnostics;
using System.Text.Json;
using MutateNet.Cli;

namespace MutateNet.Cli.Tests.Reuse;

/// <summary>
/// A repository in a temp folder with one base run's verdicts in it. Every sum in the mutated project has a test of its own that
/// is strict at first: it kills the mutants of its sum. Each edit makes one test lenient, so that a run which still
/// says "Killed" for that sum shows a stale verdict.
/// </summary>
internal sealed class ReuseSandbox : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-reuse-").FullName;

    public string Path(string relative) => System.IO.Path.Combine(_root, relative);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A test host may still hold a file for a moment.
        }
    }

    public void Write(string relative, string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path(relative))!);
        File.WriteAllText(Path(relative), text);
    }

    public void Replace(string relative, string old, string @new)
    {
        string text = File.ReadAllText(Path(relative));
        text.ShouldContain(old);
        File.WriteAllText(Path(relative), text.Replace(old, @new, StringComparison.Ordinal));
    }

    /// <summary>The same repository in another folder, without what a build or a run left.</summary>
    public ReuseSandbox Copy()
    {
        var copy = new ReuseSandbox();
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            string relative = System.IO.Path.GetRelativePath(_root, file);
            if (!relative.Split(System.IO.Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj" or ".mutate" or "target" or "__pycache__"))
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy.Path(relative))!);
                File.Copy(file, copy.Path(relative));
            }
        }

        Directory.CreateDirectory(copy.Path(".git"));
        return copy;
    }

    public async Task DotnetAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("dotnet", arguments) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = _root })!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        process.ExitCode.ShouldBe(0, await output + await error);
    }

    /// <summary>Whether to start the tool in the repository's folder, as people do: its global.json then says which SDK builds.</summary>
    public bool InItsFolder { get; set; }

    /// <summary>Runs mutate.net with the incremental file and returns the verdict of every mutant, and whether it was reused.</summary>
    public async Task<Verdicts> RunAsync(string[] arguments)
    {
        string[] all = ["run", .. arguments.Select(a => a.Replace("{root}", _root, StringComparison.Ordinal)), "--output", Path(".mutate"), "--incremental-file", Path("mutate-incremental.json"), "--concurrency", "2", "--reporter", "json"];
        if (InItsFolder)
        {
            await DotnetAsync([Tool(), .. all]);
        }
        else
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int exit = await CliApp.RunAsync(all, "mutate", output, error, TestContext.Current.CancellationToken);
            exit.ShouldBe(CliApp.Success, output.ToString() + error);
        }

        using JsonDocument report = JsonDocument.Parse(await File.ReadAllTextAsync(Path(".mutate/mutate-report.json"), TestContext.Current.CancellationToken));
        return new Verdicts([.. report.RootElement.GetProperty("projects").EnumerateArray()
            .SelectMany(p => p.GetProperty("files").EnumerateArray())
            .SelectMany(f => f.GetProperty("mutants").EnumerateArray().Select(m => new Verdict(
                $"{f.GetProperty("path").GetString()}:{m.GetProperty("location").GetProperty("startLine").GetInt32()} {m.GetProperty("mutatorId").GetString()} {m.GetProperty("replacementText").GetString()}",
                m.GetProperty("status").GetString()!,
                m.GetProperty("reused").GetBoolean())))]);
    }

    // From its own output: that of the tests lacks what ASP.NET Core brings.
    private static string Tool() => AppContext.BaseDirectory.Replace(System.IO.Path.Combine("tests", "Mutate.Cli.Tests"), System.IO.Path.Combine("src", "Mutate.Tool"), StringComparison.Ordinal) + "dotnet-mutate.dll";

    /// <summary>Compares a run that may reuse verdicts with one that tests every mutant, on a copy of this repository after <paramref name="edit"/>.</summary>
    /// <param name="before">The verdicts that the copy starts with.</param>
    /// <param name="edit">The change.</param>
    /// <param name="arguments">What to run.</param>
    /// <returns>The run that may reuse verdicts.</returns>
    public async Task<Verdicts> CompareAsync(Verdicts before, Action<ReuseSandbox> edit, string[] arguments)
    {
        using ReuseSandbox copy = Copy();
        edit(copy);
        Verdicts reusing = await copy.RunAsync(arguments);
        Verdicts forced = await copy.RunAsync([.. arguments, "--force"]);
        forced.Reused.ShouldBe(0);
        reusing.Statuses.ShouldBe(forced.Statuses);
        // Otherwise the case would prove nothing.
        forced.Statuses.ShouldNotBe(before.Statuses);
        return reusing;
    }
}

internal sealed record Verdict(string Mutant, string Status, bool Reused);

internal sealed record Verdicts(IReadOnlyList<Verdict> All)
{
    public int Reused => All.Count(v => v.Reused);

    public IReadOnlyList<string> Statuses => [.. All.Select(v => $"{v.Mutant}: {(v.Status is "HitLimit" or "Timeout" ? "Killed" : v.Status)}").Order(StringComparer.Ordinal)];
}
