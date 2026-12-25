using System.Diagnostics;
using Microsoft.CodeAnalysis;
using MutateNet.Core;
using MutateNet.CSharp.Loading;
using MutateNet.Testing;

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
        Dotnet("restore");
    }

    /// <summary>Saved inputs count only while the assemblies of the referenced projects are there: those tests build.</summary>
    private void Dotnet(string verb)
    {
        using Process dotnet = Process.Start(new ProcessStartInfo("dotnet", [verb, App]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = dotnet.StandardOutput.ReadToEnd() + dotnet.StandardError.ReadToEnd();
        dotnet.WaitForExit();
        (dotnet.ExitCode == 0).ShouldBeTrue(output);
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
        Dotnet("build");
        var properties = new Dictionary<string, string> { ["Extra"] = "FOO", ["runanalyzers"] = "maybe" };
        var session = new ProjectLoadSession();
        LoadedProject app = await new CallersContext().CheckAsync(() => ProjectLoader.LoadAsync(App, properties, useCache: true, session, Token));
        Microsoft.CodeAnalysis.MSBuild.MSBuildWorkspace workspace = session.Workspace(properties);
        LoadedProject library = await new CallersContext().CheckAsync(() => ProjectLoader.LoadAsync(Library, properties, useCache: true, session, Token));

        Assert.Multiple(
            () => (app.Name, app.ProjectPath, app.AssemblyName, app.FromCache).ShouldBe(("App", App, "App.Built", false)),
            () => app.OutputPath.ShouldEndWith("App.Built.dll", Case.Sensitive),
            () => app.Warnings.ShouldBeEmpty(),
            () => app.Compilation.GetDiagnostics(Token).Where(d => d.Severity == DiagnosticSeverity.Error).ShouldBeEmpty(),
            () => app.Compilation.GetTypeByMetadataName("A")!.GetMembers("Foo").ShouldNotBeEmpty(),
            () => app.GeneratorOutput.ShouldHaveSingleItem().ShouldEndWith("RegexGenerator.g.cs", Case.Sensitive),
            () => app.Compilation.SyntaxTrees.Select(t => t.FilePath).ShouldContain(app.GeneratorOutput.Single()),
            () => new[] { "FOO", "DESIGN_true", "ANALYZERS_maybe" }.ShouldBeSubsetOf(Symbols(app)),
            // The library came with the app: it is not opened twice.
            () => (library.Name, library.FromCache).ShouldBe(("Library", false)),
            () => session.Workspace(properties).ShouldBeSameAs(workspace),
            () => workspace.CurrentSolution.Projects.Select(p => p.Name).Order().ShouldBe(["App", "Library"]));

        session.Dispose();
        workspace.CurrentSolution.Projects.ShouldBeEmpty();

        LoadedProject again = await ProjectLoader.LoadAsync(App, properties, useCache: true, Token);
        Assert.Multiple(
            () => again.FromCache.ShouldBeTrue(),
            () => again.GeneratorOutput.ShouldHaveSingleItem().ShouldEndWith("RegexGenerator.g.cs", Case.Sensitive));
        (await ProjectLoader.LoadAsync(App, properties, useCache: false, Token)).FromCache.ShouldBeFalse();
        LoadedProject plain = await ProjectLoader.LoadAsync(App, properties: null, useCache: true, Token);
        Assert.Multiple(
            () => plain.FromCache.ShouldBeFalse(), // saved with other properties
            () => plain.Compilation.GetTypeByMetadataName("A")!.GetMembers("Foo").ShouldBeEmpty(),
            () => new[] { "DESIGN_true", "ANALYZERS_false" }.ShouldBeSubsetOf(Symbols(plain)));
    }

    private static HashSet<string> Symbols(LoadedProject project) =>
        [.. project.Compilation.SyntaxTrees[0].Options.PreprocessorSymbolNames];

    [Fact]
    public async Task What_MSBuild_complains_about_is_a_warning_and_a_library_for_several_frameworks_is_loaded_for_the_newest()
    {
        Write("App/App.csproj", File.ReadAllText(App).Replace("</ItemGroup>", "<ProjectReference Include=\"..\\Gone\\Gone.csproj\" /></ItemGroup>", StringComparison.Ordinal));
        Write("Library/Library.csproj", File.ReadAllText(Library).Replace("<TargetFramework>net11.0</TargetFramework>", "<TargetFrameworks>net10.0;net11.0</TargetFrameworks>", StringComparison.Ordinal));
        using var session = new ProjectLoadSession();

        LoadedProject app = await ProjectLoader.LoadAsync(App, null, useCache: false, session, Token);
        LoadedProject library = await ProjectLoader.LoadAsync(Library, null, useCache: false, session, Token);

        Assert.Contains(app.Warnings, w => w.StartsWith("Failure: ", StringComparison.Ordinal) && w.Contains("Gone.csproj", StringComparison.Ordinal));
        Assert.Contains("NET11_0", Symbols(library));
        Assert.Equal(("Library", "net11.0"), (library.Name, library.TargetFramework));
        Assert.Null(app.TargetFramework);
        Assert.Empty(app.TargetFrameworks);
    }

    [Fact]
    public async Task Each_target_framework_has_its_own_saved_inputs()
    {
        string props = Path.Combine(_root, "Library", "Library.csproj");
        File.WriteAllText(props, File.ReadAllText(props).Replace("<TargetFramework>net11.0</TargetFramework>", "<TargetFrameworks>net10.0;net11.0;net11.0-browser</TargetFrameworks>", StringComparison.Ordinal));
        File.AppendAllText(Path.Combine(_root, "Library", "L.cs"), """

            #if BROWSER
            public static class InBrowser;
            #endif
            """);
        async Task<LoadedProject> LoadAsync(string framework) =>
            await ProjectLoader.LoadAsync(Library, null, useCache: true, session: null, new FrameworkSelection { Preferred = framework }, Token);

        LoadedProject ten = await LoadAsync("net10.0");
        LoadedProject browser = await LoadAsync("net11.0-browser");

        Assert.Multiple(
            () => (ten.FromCache, ten.TargetFramework, browser.FromCache, browser.TargetFramework).ShouldBe((false, "net10.0", false, "net11.0-browser")),
            () => ten.Compilation.GetTypeByMetadataName("InBrowser").ShouldBeNull());
        browser.Compilation.GetTypeByMetadataName("InBrowser").ShouldNotBeNull();
        ten.OutputPath!.ShouldContain(Path.Combine("net10.0", "Library.dll"), Case.Sensitive);

        ten = await LoadAsync("net10.0");
        browser = await LoadAsync("net11.0-browser");
        Assert.Multiple(
            () => (ten.FromCache, ten.TargetFramework, browser.FromCache, browser.TargetFramework).ShouldBe((true, "net10.0", true, "net11.0-browser")),
            () => ten.TargetFrameworks.ShouldBe(["net10.0", "net11.0", "net11.0-browser"]),
            () => Symbols(ten).ShouldContain("NET10_0"),
            () => Symbols(browser).ShouldContain("BROWSER"));

        var module = new CSharpLanguageModule();
        MutationBuildResult built = await module.BuildAsync(new MutationBuildRequest(Library, Path.Combine(_root, "out"), MutationFilter.All) { Frameworks = new FrameworkSelection { Preferred = "net10.0" } }, Token);
        Assert.Multiple(
            () => built.TargetFramework.ShouldBe("net10.0"),
            () => built.OtherTargetFrameworks.ShouldBe(["net11.0", "net11.0-browser"]));

        ProjectLoader.InvalidateCache(Library);
        (await LoadAsync("net10.0")).FromCache.ShouldBeFalse();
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
        Dotnet("build");
        var request = new MutationBuildRequest(App, Path.Combine(_root, "out"), MutationFilter.All);
        var module = new CSharpLanguageModule();
        MutationBuildResult first = await module.BuildAsync(request, Token);
        Assert.Multiple(
            () => first.Errors.ShouldBeEmpty(),
            () => first.Timings!.Phases[0].Key.ShouldBe("load (msbuild)"));
        MutationBuildResult second = await module.BuildAsync(request, Token);
        Assert.Multiple(
            () => second.LoadedFromCache.ShouldBeTrue(),
            () => second.Timings!.Phases[0].Key.ShouldBe("load (cache)"));

        File.AppendAllText(Path.Combine(_root, "App", "A.cs"), "class Broken { int X() => \"\"; }");
        MutationBuildResult result = await new CallersContext().CheckAsync(() => module.BuildAsync(request, Token));

        Assert.Multiple(
            () => result.LoadedFromCache.ShouldBeFalse(),
            () => result.ArtifactPath.ShouldBeNull(),
            () => result.Errors.ShouldHaveSingleItem().ShouldContain("CS0029", Case.Sensitive));
    }

    [Fact]
    public async Task Only_csharp_projects_load()
    {
        Write("Basic/Basic.vbproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        NotSupportedException exception = await Should.ThrowAsync<NotSupportedException>(() => ProjectLoader.LoadAsync(Path.Combine(_root, "Basic", "Basic.vbproj"), null, useCache: true, Token));
        exception.Message.ShouldBe("Basic is a Visual Basic project; only C# is supported.");
        await new CallersContext().ThrowsAsync<NotSupportedException>(() => ProjectLoader.LoadAsync(Path.Combine(_root, "Basic", "Basic.vbproj"), null, useCache: false, Token));
    }
}
