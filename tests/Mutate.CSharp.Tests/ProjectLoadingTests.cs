using System.Diagnostics;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>End to end through MSBuildWorkspace and the compiler-inputs cache, on a copy of tests/fixtures/Calculator.</summary>
public sealed class ProjectLoadingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-tests", Guid.NewGuid().ToString("N"));

    public ProjectLoadingTests()
    {
        string source = Path.Combine(RepositoryRoot(), "tests", "fixtures", "Calculator");
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Calculator.csproj"), File.ReadAllText(Path.Combine(source, "Calculator.csproj")));
        File.WriteAllText(Path.Combine(_root, "Calculator.cs"), File.ReadAllText(Path.Combine(source, "Calculator.cs")));
        // Isolate from the repository's build settings, as a user project would be.
        File.WriteAllText(Path.Combine(_root, "Directory.Build.props"), "<Project><PropertyGroup><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(_root, "Directory.Packages.props"), "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>");
        Run("dotnet", "restore Calculator.csproj");
    }

    private string Project => Path.Combine(_root, "Calculator.csproj");

    [Fact]
    public async Task A_cached_load_produces_the_same_mutants_as_a_full_load_and_new_files_invalidate_it()
    {
        var module = new CSharpLanguageModule();
        var request = new MutationBuildRequest(Project, Path.Combine(_root, ".mutate"), MutationFilter.All);

        MutationBuildResult cold = await module.BuildAsync(request, TestContext.Current.CancellationToken);
        MutationBuildResult warm = await module.BuildAsync(request, TestContext.Current.CancellationToken);

        Assert.Empty(cold.Errors);
        Assert.Empty(warm.Errors);
        Assert.False(cold.LoadedFromCache);
        Assert.True(warm.LoadedFromCache);
        Assert.NotEmpty(cold.Mutants);
        Assert.Equal(
            cold.Mutants.Select(m => (m.Id, m.Key, m.MutatorId, m.Status)),
            warm.Mutants.Select(m => (m.Id, m.Key, m.MutatorId, m.Status)));
        Assert.True(File.Exists(warm.ArtifactPath));

        // A new source file changes what MSBuild would compile, so the next load goes through MSBuild again.
        File.WriteAllText(Path.Combine(_root, "Extra.cs"), "namespace Calculator { public static class Extra { public static int Twice(int x) => x * 2; } }");
        MutationBuildResult afterAdd = await module.BuildAsync(request, TestContext.Current.CancellationToken);
        Assert.False(afterAdd.LoadedFromCache);
        Assert.Contains(afterAdd.Mutants, m => m.FilePath == "Extra.cs");

        // Editing an existing file keeps the cache (only the inputs list is cached, not file contents).
        File.AppendAllText(Path.Combine(_root, "Extra.cs"), "\nnamespace Calculator { public static class More { public static int Half(int x) => x / 2; } }");
        MutationBuildResult afterEdit = await module.BuildAsync(request, TestContext.Current.CancellationToken);
        Assert.True(afterEdit.LoadedFromCache);
        Assert.Contains(afterEdit.Mutants, m => m.MutatorId == "arith.div-to-mul" && m.FilePath == "Extra.cs");
    }

    [Fact]
    public async Task The_mutated_assembly_keeps_the_embedded_resources_of_the_built_one()
    {
        File.WriteAllText(Path.Combine(_root, "greeting.txt"), "hello");
        File.WriteAllText(Path.Combine(_root, "empty.txt"), "");
        File.WriteAllText(Project, File.ReadAllText(Project).Replace(
            "</Project>",
            "<ItemGroup><EmbeddedResource Include=\"empty.txt;greeting.txt\" LogicalName=\"%(Filename)\" /></ItemGroup></Project>",
            StringComparison.Ordinal));
        Run("dotnet", "build Calculator.csproj");

        // With the inputs from MSBuild, then from the cache.
        for (int run = 0; run < 2; run++)
        {
            MutationBuildResult result = await new CSharpLanguageModule().BuildAsync(
                new MutationBuildRequest(Project, Path.Combine(_root, ".mutate"), MutationFilter.All), TestContext.Current.CancellationToken);

            Assert.Empty(result.Errors);
            var mutated = System.Reflection.Assembly.Load(File.ReadAllBytes(result.ArtifactPath!));
            Assert.Equal(["empty", "greeting"], mutated.GetManifestResourceNames().Order());
            using var reader = new StreamReader(mutated.GetManifestResourceStream("greeting")!);
            Assert.Equal("hello", reader.ReadToEnd());
            Assert.Equal(0, mutated.GetManifestResourceStream("empty")!.Length);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // The build host can hold files for a moment; a leftover temp folder is harmless.
        }
    }

    private void Run(string fileName, string arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{fileName} {arguments} failed:{Environment.NewLine}{output}");
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "mutate.net.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }
}
