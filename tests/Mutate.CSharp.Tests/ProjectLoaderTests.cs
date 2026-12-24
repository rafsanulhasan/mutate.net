using System.Diagnostics;
using Microsoft.CodeAnalysis;
using MutateNet.Core;
using MutateNet.CSharp.Loading;

namespace MutateNet.CSharp.Tests;

/// <summary>What a load through MSBuild takes from the project, and how it treats the saved compiler inputs.</summary>
public sealed class ProjectLoaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-loader-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string App => Path.Combine(_root, "App", "App.csproj");

    private string Library => Path.Combine(_root, "Library", "Library.csproj");

    private string Cache => Path.Combine(_root, "App", "obj", "mutate");

    public ProjectLoaderTests()
    {
        const string Properties = "<TargetFramework>net11.0</TargetFramework><ImplicitUsings>disable</ImplicitUsings><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>";
        Write("Directory.Build.props", "<Project />"); // nothing from the folders above
        Write("Directory.Packages.props", "<Project />");
        Write("Library/Library.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{Properties}</PropertyGroup></Project>");
        Write("Library/L.cs", "public static class L { public static int Two => 2; }");
        Write("App/App.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>{Properties}<AssemblyName>App.Built</AssemblyName><DefineConstants>$(DefineConstants);$(Extra);DESIGN_$(DesignTimeBuild);ANALYZERS_$(RunAnalyzers)</DefineConstants></PropertyGroup>
              <ItemGroup><ProjectReference Include="..\Library\Library.csproj" /></ItemGroup>
            </Project>
            """);
        Write("App/A.cs", """
            using System.Text.RegularExpressions;
            public static partial class A
            {
                [GeneratedRegex("a+")]
                public static partial Regex Letters();
            #if FOO
                public static int Foo(int a) => a + L.Two;
            #endif
            }
            """);
        using Process build = Process.Start(new ProcessStartInfo("dotnet", ["build", App]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = build.StandardOutput.ReadToEnd() + build.StandardError.ReadToEnd();
        build.WaitForExit();
        Assert.True(build.ExitCode == 0, output);
    }

    private void Write(string path, string text)
    {
        path = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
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

    [Fact]
    public async Task Projects_load_with_their_properties_and_generated_code_and_a_session_shares_its_workspace()
    {
        var properties = new Dictionary<string, string> { ["Extra"] = "FOO", ["runanalyzers"] = "maybe" };
        var session = new ProjectLoadSession();
        LoadedProject app = await ProjectLoader.LoadAsync(App, properties, useCache: true, session, Token);
        Microsoft.CodeAnalysis.MSBuild.MSBuildWorkspace workspace = session.Workspace(properties);
        LoadedProject library = await ProjectLoader.LoadAsync(Library, properties, useCache: true, session, Token);

        Assert.Equal(("App", App, "App.Built", false), (app.Name, app.ProjectPath, app.AssemblyName, app.FromCache));
        Assert.EndsWith("App.Built.dll", app.OutputPath, StringComparison.Ordinal);
        Assert.Empty(app.Warnings);
        Assert.Empty(app.Compilation.GetDiagnostics(Token).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.NotEmpty(app.Compilation.GetTypeByMetadataName("A")!.GetMembers("Foo"));
        Assert.EndsWith("RegexGenerator.g.cs", Assert.Single(app.GeneratorOutput), StringComparison.Ordinal);
        Assert.Contains(app.GeneratorOutput.Single(), app.Compilation.SyntaxTrees.Select(t => t.FilePath));
        Assert.Superset(new HashSet<string> { "FOO", "DESIGN_true", "ANALYZERS_maybe" }, Symbols(app));
        // The library came with the app: it is not opened twice.
        Assert.Equal(("Library", false), (library.Name, library.FromCache));
        Assert.Same(workspace, session.Workspace(properties));
        Assert.Equal(["App", "Library"], workspace.CurrentSolution.Projects.Select(p => p.Name).Order());

        session.Dispose();
        Assert.Empty(workspace.CurrentSolution.Projects);

        LoadedProject again = await ProjectLoader.LoadAsync(App, properties, useCache: true, Token);
        Assert.True(again.FromCache);
        Assert.EndsWith("RegexGenerator.g.cs", Assert.Single(again.GeneratorOutput), StringComparison.Ordinal);
        Assert.False((await ProjectLoader.LoadAsync(App, properties, useCache: false, Token)).FromCache);
        LoadedProject plain = await ProjectLoader.LoadAsync(App, properties: null, useCache: true, Token);
        Assert.False(plain.FromCache); // saved with other properties
        Assert.Empty(plain.Compilation.GetTypeByMetadataName("A")!.GetMembers("Foo"));
        Assert.Superset(new HashSet<string> { "DESIGN_true", "ANALYZERS_false" }, Symbols(plain));
    }

    private static HashSet<string> Symbols(LoadedProject project) =>
        [.. project.Compilation.SyntaxTrees[0].Options.PreprocessorSymbolNames];

    [Fact]
    public async Task What_MSBuild_complains_about_is_a_warning_and_a_library_for_several_frameworks_is_loaded_for_the_first()
    {
        Write("App/App.csproj", File.ReadAllText(App).Replace("</ItemGroup>", "<ProjectReference Include=\"..\\Gone\\Gone.csproj\" /></ItemGroup>", StringComparison.Ordinal));
        Write("Library/Library.csproj", File.ReadAllText(Library).Replace("<TargetFramework>net11.0</TargetFramework>", "<TargetFrameworks>net11.0;net10.0</TargetFrameworks>", StringComparison.Ordinal));
        using var session = new ProjectLoadSession();

        LoadedProject app = await ProjectLoader.LoadAsync(App, null, useCache: false, session, Token);
        LoadedProject library = await ProjectLoader.LoadAsync(Library, null, useCache: false, session, Token);

        Assert.Contains(app.Warnings, w => w.StartsWith("Failure: ", StringComparison.Ordinal) && w.Contains("Gone.csproj", StringComparison.Ordinal));
        Assert.Contains("NET11_0", Symbols(library));
    }

    [Fact]
    public async Task Inputs_that_cannot_be_saved_give_a_warning()
    {
        File.WriteAllText(Cache, "in the way");
        LoadedProject app = await ProjectLoader.LoadAsync(App, null, useCache: true, Token);
        Assert.StartsWith("Could not save the project inputs cache: ", Assert.Single(app.Warnings), StringComparison.Ordinal);

        File.Delete(Cache);
        Directory.CreateDirectory(Path.Combine(Cache, "App.inputs.json.tmp"));
        app = await ProjectLoader.LoadAsync(App, null, useCache: true, Token);
        Assert.StartsWith("Could not save the project inputs cache: ", Assert.Single(app.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_with_saved_inputs_are_checked_with_a_full_load()
    {
        var request = new MutationBuildRequest(App, Path.Combine(_root, "out"), MutationFilter.All);
        var module = new CSharpLanguageModule();
        MutationBuildResult first = await module.BuildAsync(request, Token);
        Assert.Empty(first.Errors);
        Assert.Equal("load (msbuild)", first.Timings!.Phases[0].Key);
        MutationBuildResult second = await module.BuildAsync(request, Token);
        Assert.True(second.LoadedFromCache);
        Assert.Equal("load (cache)", second.Timings!.Phases[0].Key);

        File.AppendAllText(Path.Combine(_root, "App", "A.cs"), "class Broken { int X() => \"\"; }");
        MutationBuildResult result = await module.BuildAsync(request, Token);

        Assert.False(result.LoadedFromCache);
        Assert.Null(result.ArtifactPath);
        Assert.Contains("CS0029", Assert.Single(result.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_csharp_projects_load()
    {
        Write("Basic/Basic.vbproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        NotSupportedException exception = await Assert.ThrowsAsync<NotSupportedException>(() => ProjectLoader.LoadAsync(Path.Combine(_root, "Basic", "Basic.vbproj"), null, useCache: true, Token));
        Assert.Equal("Basic is a Visual Basic project; only C# is supported.", exception.Message);
    }
}
