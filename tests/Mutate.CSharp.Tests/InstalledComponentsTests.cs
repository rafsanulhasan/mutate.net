using MutateNet.Cli;
using MutateNet.JavaScript;

namespace MutateNet.CSharp.Tests;

public sealed class InstalledComponentsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-components-").FullName;

    [Fact]
    public void An_install_without_a_components_folder_has_everything()
    {
        Assert.Null(new InstalledComponents(_directory).MissingMessage("fsharp"));
    }

    [Fact]
    public void A_component_that_was_left_out_is_named_with_how_to_add_it()
    {
        Install("core", "Add it: sudo apt install mutate-net-{0}\n");
        Install("js", "");
        var components = new InstalledComponents(_directory);

        Assert.Null(components.MissingMessage("js"));
        Assert.Equal(
            "This install of mutate.net has no F# support (component 'fsharp'). Add it: sudo apt install mutate-net-fsharp",
            components.MissingMessage("fsharp"));
    }

    [Fact]
    public void The_installers_offer_the_components_the_tool_knows()
    {
        string[] offered = [.. File.ReadLines(Path.Combine(RepositoryRoot(), "build", "installers", "components.tsv"))
            .Where(l => l.Length > 0 && l[0] != '#')
            .Select(l => l.Split('|')[0])];

        Assert.Equal(offered.Order(StringComparer.Ordinal), InstalledComponents.All.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_JavaScript_runner_has_a_component()
    {
        Assert.All(JavaScriptTestRunnerOptions.Runners, r => Assert.Contains(InstalledComponents.ForJavaScriptRunner(r), InstalledComponents.All));
    }

    [Fact]
    public void A_reporter_that_was_left_out_is_named_and_is_no_default()
    {
        Install("core", "hint {0}");
        Install("reporter-pdf", "");
        var components = new InstalledComponents(_directory);

        Assert.Null(components.MissingReporterMessage(["json", "pdf"]));
        Assert.Equal(
            "This install of mutate.net has no HTML reporter (component 'reporter-html'). hint reporter-html",
            components.MissingReporterMessage(["json", "html"]));
        Assert.Equal(["json"], components.DefaultReporters);
        Install("reporter-html", "");
        Assert.Equal(["json", "html"], components.DefaultReporters);
    }

    [Fact]
    public void A_test_project_needs_the_components_of_its_platform_and_framework()
    {
        string tests = typeof(InstalledComponentsTests).Assembly.Location; // xUnit v3 on Microsoft.Testing.Platform
        var components = new InstalledComponents(_directory);
        Assert.Null(components.MissingForTests(tests));

        Install("core", "hint");
        Assert.Contains("'dotnet-runner-mtp'", components.MissingForTests(tests), StringComparison.Ordinal);
        Install("dotnet-runner-mtp", "");
        Assert.Contains("'dotnet-framework-xunit'", components.MissingForTests(tests), StringComparison.Ordinal);
        foreach (string framework in InstalledComponents.FrameworksOf(tests))
        {
            Install(framework, "");
        }

        Assert.Null(components.MissingForTests(tests));
    }

    [Theory]
    [InlineData("App.csproj", "csharp")]
    [InlineData("App.fsproj", "fsharp")]
    [InlineData("package.json", "js")]
    [InlineData("Cargo.toml", "rust")]
    [InlineData("go.mod", "go")]
    [InlineData("pyproject.toml", "python")]
    public void A_project_file_decides_the_component(string file, string component)
    {
        Assert.Equal(component, InstalledComponents.ForProject(Path.Combine(_directory, file)));
    }

    [Theory]
    [InlineData(null, "csharp")]
    [InlineData("F#", "fsharp")]
    [InlineData("typescript", "js")]
    [InlineData("golang", "go")]
    [InlineData("cobol", null)]
    public void A_language_name_decides_the_component(string? language, string? component)
    {
        Assert.Equal(component, InstalledComponents.ForLanguage(language));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Directory.Build.props")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory ?? throw new InvalidOperationException("The repository was not found.");
    }

    private void Install(string component, string content)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_directory, "components")).FullName;
        File.WriteAllText(Path.Combine(folder, component), content);
    }
}
