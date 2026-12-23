using System.Diagnostics;
using MutateNet.Core;
using MutateNet.CSharp;

[assembly: AssemblyFixture(typeof(MutateNet.Mtp.Tests.SampleFixture))]

namespace MutateNet.Mtp.Tests;

/// <summary>
/// Builds tests/fixtures/Calculator.Tests and mutates tests/fixtures/Calculator once for every test in this assembly.
/// Each test gets its own working directory, so runners don't share a sandbox.
/// </summary>
public sealed class SampleFixture : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-").FullName;

    public string TestApplication { get; private set; } = "";

    public string MutatedAssembly { get; private set; } = "";

    public IReadOnlyList<Mutant> Mutants { get; private set; } = [];

    public string NewWorkingDirectory() => Directory.CreateDirectory(Path.Combine(_root, "run-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public async ValueTask InitializeAsync()
    {
        string repo = FindRepositoryRoot();
        string testProject = Path.Combine(repo, "tests", "fixtures", "Calculator.Tests", "Calculator.Tests.csproj");
        string output = Path.Combine(_root, "tests-bin");
        await RunAsync("dotnet", $"build \"{testProject}\" -c Release -o \"{output}\" -nologo -v q");
        TestApplication = Path.Combine(output, "Calculator.Tests.dll");

        var module = new CSharpLanguageModule();
        MutationBuildResult result = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(repo, "tests", "fixtures", "Calculator", "Calculator.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All),
            CancellationToken.None);
        Assert.Empty(result.Errors);
        MutatedAssembly = result.ArtifactPath!;
        Mutants = result.Mutants;
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A host may still hold a file for a moment; the temp folder is cleaned up eventually.
        }
        catch (UnauthorizedAccessException)
        {
        }

        return ValueTask.CompletedTask;
    }

    internal static string FindRepositoryRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "mutate.net.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }

    internal static async Task RunAsync(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"{file} {arguments} failed:\n{await stdout}\n{await stderr}");
    }
}
