using MutateNet.Cli;
using MutateNet.JavaScript;

namespace MutateNet.Cli.Tests;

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
        string[] offered = [.. File.ReadLines(Path.Combine(RepositoryRoot(), "build", "installers", "mutate-net", "components.tsv"))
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
    [InlineData("csharp", "C# support")]
    [InlineData("fsharp", "F# support")]
    [InlineData("dotnet-runner-mtp", "Microsoft.Testing.Platform support")]
    [InlineData("dotnet-runner-vstest", "VSTest support")]
    [InlineData("dotnet-framework-xunit", "xUnit support")]
    [InlineData("dotnet-framework-nunit", "NUnit support")]
    [InlineData("dotnet-framework-mstest", "MSTest support")]
    [InlineData("dotnet-framework-tunit", "TUnit support")]
    [InlineData("dotnet-framework-bunit", "bUnit support")]
    [InlineData("dotnet-framework-property", "FsCheck and CsCheck support")]
    [InlineData("dotnet-framework-architecture", "NetArchTest and ArchUnitNET support")]
    [InlineData("js", "JavaScript/TypeScript support")]
    [InlineData("js-runner-vitest", "Vitest support")]
    [InlineData("js-runner-jest", "Jest support")]
    [InlineData("js-runner-karma", "Karma support")]
    [InlineData("js-runner-tap", "node:test, node-tap and tape support")]
    [InlineData("js-runner-command", "support for other test commands")]
    [InlineData("js-framework-mocha", "Mocha support")]
    [InlineData("js-framework-jasmine", "Jasmine support")]
    [InlineData("js-framework-cucumber", "Cucumber support")]
    [InlineData("python", "Python support")]
    [InlineData("go", "Go support")]
    [InlineData("rust", "Rust support")]
    [InlineData("java", "Java support")]
    [InlineData("cpp", "C, C++ and assembly support")]
    [InlineData("php", "PHP support")]
    [InlineData("wasm", "WebAssembly support")]
    [InlineData("native", "machine code support")]
    [InlineData("llvm", "LLVM IR support")]
    [InlineData("reporter-html", "HTML reporter")]
    [InlineData("reporter-markdown", "Markdown reporter")]
    [InlineData("reporter-pdf", "PDF reporter")]
    [InlineData("reporter-stryker", "Stryker reporter")]
    [InlineData("reporter-toon", "TOON reporter")]
    [InlineData("reporter-github", "GitHub reporter")]
    [InlineData("reporter-dashboard", "dashboard reporter")]
    [InlineData("tool-suggest-tests", "test suggestions")]
    [InlineData("tool-ts-checker", "TypeScript checker")]
    [InlineData("something-new", "something-new")]
    public void Every_component_has_a_name_in_words(string component, string name)
    {
        Install("core", "");

        Assert.Equal($"This install of mutate.net has no {name} (component '{component}').", new InstalledComponents(_directory).MissingMessage(component));
    }

    [Theory]
    [InlineData("xunit.v3.core", "dotnet-framework-xunit")]
    [InlineData("nunit.framework", "dotnet-framework-nunit")]
    [InlineData("MSTest.TestFramework", "dotnet-framework-mstest")]
    [InlineData("Microsoft.VisualStudio.TestPlatform.TestFramework", "dotnet-framework-mstest")]
    [InlineData("TUnit.Core", "dotnet-framework-tunit")]
    [InlineData("Bunit.Core", "dotnet-framework-bunit")]
    [InlineData("FsCheck.Xunit", "dotnet-framework-property")]
    [InlineData("CsCheck", "dotnet-framework-property")]
    [InlineData("NetArchTest.Rules", "dotnet-framework-architecture")]
    [InlineData("ArchUnitNET", "dotnet-framework-architecture")]
    [InlineData("System.Text.Json")]
    public void A_reference_shows_the_test_framework(string reference, params string[] components)
    {
        Assert.Equal(components, InstalledComponents.FrameworksOf(TestAssembly.Write(_directory, "A.Tests", [reference, reference.ToUpperInvariant()])));
    }

    [Fact]
    public void Test_frameworks_are_listed_once_each_in_a_fixed_order()
    {
        string tests = TestAssembly.Write(_directory, "A.Tests", ["CsCheck", "FsCheck", "xunit.assert", "xunit.core"]);

        Assert.Equal(["dotnet-framework-xunit", "dotnet-framework-property"], InstalledComponents.FrameworksOf(tests));
    }

    [Fact]
    public void What_is_no_assembly_has_no_test_frameworks()
    {
        File.WriteAllText(Path.Combine(_directory, "text.dll"), "not an assembly");
        Install("core", "hint");
        Install("dotnet-runner-mtp", "");

        Assert.Empty(InstalledComponents.FrameworksOf(Path.Combine(_directory, "text.dll")));
        Assert.Empty(InstalledComponents.FrameworksOf(Path.Combine(_directory, "missing.dll")));
        Assert.Null(new InstalledComponents(_directory).MissingForTests(Path.Combine(_directory, "text.dll")));
    }

    [Fact]
    public void The_test_platform_is_looked_at_before_the_frameworks()
    {
        Install("core", "hint {0}");
        string tests = TestAssembly.Write(_directory, "A.Tests", ["nunit.framework"]);
        Assert.Equal("A.Tests.dll: This install of mutate.net has no Microsoft.Testing.Platform support (component 'dotnet-runner-mtp'). hint dotnet-runner-mtp", new InstalledComponents(_directory).MissingForTests(tests));

        // The assembly has no entry point of its own, and with VSTest's host beside it only VSTest can run it.
        File.WriteAllText(Path.Combine(_directory, "testhost.dll"), "");
        Assert.Equal("A.Tests.dll: This install of mutate.net has no VSTest support (component 'dotnet-runner-vstest'). hint dotnet-runner-vstest", new InstalledComponents(_directory).MissingForTests(tests));
        Install("dotnet-runner-vstest", "");
        Assert.Equal("A.Tests.dll: This install of mutate.net has no NUnit support (component 'dotnet-framework-nunit'). hint dotnet-framework-nunit", new InstalledComponents(_directory).MissingForTests(tests));
    }

    [Theory]
    [InlineData("App.csproj", "csharp")]
    [InlineData("App.fsproj", "fsharp")]
    [InlineData("package.json", "js")]
    [InlineData("Cargo.toml", "rust")]
    [InlineData("go.mod", "go")]
    [InlineData("pyproject.toml", "python")]
    [InlineData("pom.xml", "java")]
    [InlineData("build.gradle", "java")]
    [InlineData("build.gradle.kts", "java")]
    [InlineData("CMakeLists.txt", "cpp")]
    [InlineData("composer.json", "php")]
    public void A_project_file_decides_the_component(string file, string component)
    {
        Assert.Equal(component, InstalledComponents.ForProject(Path.Combine(_directory, file)));
    }

    [Theory]
    [InlineData(null, "csharp")]
    [InlineData("csharp", "csharp")]
    [InlineData("CS", "csharp")]
    [InlineData("C#", "csharp")]
    [InlineData("fsharp", "fsharp")]
    [InlineData("fs", "fsharp")]
    [InlineData("F#", "fsharp")]
    [InlineData("javascript", "js")]
    [InlineData("js", "js")]
    [InlineData("TypeScript", "js")]
    [InlineData("ts", "js")]
    [InlineData("rust", "rust")]
    [InlineData("rs", "rust")]
    [InlineData("go", "go")]
    [InlineData("golang", "go")]
    [InlineData("python", "python")]
    [InlineData("py", "python")]
    [InlineData("Java", "java")]
    [InlineData("c", "cpp")]
    [InlineData("C++", "cpp")]
    [InlineData("cpp", "cpp")]
    [InlineData("assembly", "cpp")]
    [InlineData("asm", "cpp")]
    [InlineData("NASM", "cpp")]
    [InlineData("php", "php")]
    [InlineData("wasm", "wasm")]
    [InlineData("WebAssembly", "wasm")]
    [InlineData("native", "native")]
    [InlineData("llvm", "llvm")]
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

    [Fact]
    public void The_first_missing_reporter_is_named()
    {
        Install("core", "");

        Assert.Contains("'reporter-pdf'", new InstalledComponents(_directory).MissingReporterMessage(["json", "pdf", "toon"]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a.csproj", true)]
    [InlineData("a.CSPROJ", true)]
    [InlineData("a.fsproj", true)]
    [InlineData("package.json", true)]
    [InlineData("a.txt", false)]
    public void Knows_the_project_files_of_every_language(string file, bool project) => InstalledComponents.IsProject(file).ShouldBe(project);
}
