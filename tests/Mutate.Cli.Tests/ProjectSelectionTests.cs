using MutateNet.Core;
namespace MutateNet.Cli.Tests;

/// <summary>Which projects several --project options, "projects", globs and test projects name.</summary>
public sealed class ProjectSelectionTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public ProjectSelectionTests()
    {
        foreach (string name in new[] { "Bills", "Shop", "Shop.Web" })
        {
            _cli.Write($"src/{name}/{name}.csproj", "<Project />");
        }

        _cli.Write("src/Tax/Tax.fsproj", "<Project />");
        _cli.Write("web/package.json", "{}");
        _cli.Write("web/node_modules/lib/package.json", "{}");
        _cli.Write("src/Shop/bin/Copy.csproj", "<Project />");
        _cli.WriteTestProject("Shop.Tests", "Shop");
        MarkedTests("All.Tests", "Bills", "Shop");
    }

    public void Dispose() => _cli.Dispose();

    private void MarkedTests(string name, params string[] references) =>
        _cli.Write($"tests/{name}/{name}.csproj", $"<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup>{string.Concat(references.Select(r => $"<ProjectReference Include=\"../../src/{r}/{r}.csproj\" />"))}</ItemGroup></Project>");

    private (ProjectSelection? Selection, string? Error) Read(MutateConfig config, params string[] args)
    {
        ProjectSelection? selection = ProjectSelection.Read(CommandLine.Parse(args), config, _cli.PathOf("config"), _cli.Root, out string? error);
        return (selection, error is null ? null : _cli.Plain(error));
    }

    private static string Names(IEnumerable<string>? projects) => string.Join(' ', projects?.Select(p => Path.GetFileName(p)) ?? []);

    [Theory]
    [InlineData("src/Bills src/Shop/Shop.csproj", "Bills.csproj Shop.csproj")]
    [InlineData("src/Shop src/Shop/Shop.csproj web", "Shop.csproj package.json")]
    [InlineData("src/**/*.csproj", "Bills.csproj Shop.Web.csproj Shop.csproj")]
    [InlineData("src/*", "Bills.csproj Shop.Web.csproj Shop.csproj Tax.fsproj")]
    [InlineData("**", "Bills.csproj Shop.Web.csproj Shop.csproj Tax.fsproj package.json")]
    [InlineData("src/** !*.Web", "Bills.csproj Shop.csproj Tax.fsproj")]
    [InlineData("src/*/", "Bills.csproj Shop.Web.csproj Shop.csproj Tax.fsproj")]
    [InlineData("src/*.Web", "Shop.Web.csproj")]
    [InlineData("src/B* src/Shop", "Bills.csproj Shop.csproj")]
    [InlineData("src/** !src/Shop/", "Bills.csproj Shop.Web.csproj Tax.fsproj")]
    [InlineData("src/** !src/Shop", "Bills.csproj Shop.Web.csproj Tax.fsproj")]
    [InlineData("src/** !src/B*/** !Tax.fsproj", "Shop.Web.csproj Shop.csproj")]
    [InlineData("./src/?ills/*.csproj", "Bills.csproj")]
    public void Paths_folders_and_globs_name_projects(string given, string expected)
    {
        (ProjectSelection? selection, string? error) = Read(new MutateConfig(), [.. given.Split(' ').SelectMany(g => new[] { "--project", g })]);

        Assert.Null(error);
        Assert.Equal(expected, Names(selection!.Projects));
        Assert.Empty(selection.TestProjects);
        Assert.Null(selection.Solution);
    }

    [Fact]
    public void A_whole_path_can_hold_the_glob()
    {
        (ProjectSelection? selection, _) = Read(new MutateConfig(), "--project", _cli.PathOf("src", "*", "*.fsproj"));

        Assert.Equal("Tax.fsproj", Names(selection!.Projects));
        Assert.True(selection.IsSingle);
    }

    [Fact]
    public void A_test_project_stands_for_the_projects_it_references()
    {
        (ProjectSelection? selection, _) = Read(new MutateConfig(), "--project", "tests/All.Tests");

        Assert.Equal("Bills.csproj Shop.csproj", Names(selection!.Projects));
        Assert.Equal("All.Tests.csproj", Names(selection.TestProjects));
    }

    [Fact]
    public void Test_projects_alone_say_what_to_mutate_when_nothing_else_does()
    {
        Assert.Equal("Bills.csproj Shop.csproj", Names(Read(new MutateConfig(), "--test-project", "tests/All.Tests/All.Tests.csproj").Selection!.Projects));
        Assert.Equal("Bills.csproj Shop.csproj", Names(Read(new MutateConfig { TestProjects = ["../tests/*"] }).Selection!.Projects));

        _cli.Write("Here.csproj", "<Project />");
        Assert.Null(Read(new MutateConfig(), "--test-project", "tests/All.Tests/All.Tests.csproj").Selection);
    }

    [Fact]
    public void The_config_names_projects_from_its_own_folder_and_the_command_line_wins()
    {
        var config = new MutateConfig { Project = "../web", Projects = ["../src/Bills", "../src/Shop"] };

        Assert.Equal("package.json Bills.csproj Shop.csproj", Names(Read(config).Selection!.Projects));
        Assert.Equal("Tax.fsproj package.json", Names(Read(config, "--project", "src/Tax", "--project", "web").Selection!.Projects));
        Assert.Equal((null, null), Read(config, "--project", "src/Tax"));
        Assert.Equal((null, null), Read(config, "--solution", "Shop.slnx"));
    }

    [Fact]
    public void A_solution_goes_with_projects_but_not_with_another_solution()
    {
        (ProjectSelection? selection, _) = Read(new MutateConfig(), "--solution", "Shop.slnx", "--project", "src/Shop", "--project", "web");
        Assert.Equal(_cli.PathOf("Shop.slnx"), selection!.Solution);
        Assert.Equal(("Shop.csproj", "package.json", false), (Names(selection.Dotnet), Names(selection.Others), selection.IsSingle));

        Assert.Equal(_cli.PathOf("Shop.slnx"), Read(new MutateConfig { Solution = "../Shop.slnx", Projects = ["../web"] }).Selection!.Solution);
        Assert.Equal("Give one solution, not both A.slnx and B.sln.", Read(new MutateConfig(), "--project", "A.slnx", "--project", "B.sln").Error);
    }

    [Theory]
    [InlineData("src/None src/Shop", "Project not found: ~/src/None")]
    [InlineData("src src/Shop", "No single project in ~/src.")]
    [InlineData("nowhere/** src/Shop", "No project matches 'nowhere/**'.")]
    [InlineData("tests/**", "The projects given are all test projects. Name the projects to mutate.")]
    [InlineData("tests/** tests/*", "The projects given are all test projects. Name the projects to mutate.")]
    [InlineData("!Shop", "The projects given are all excluded.")]
    [InlineData("src/Shop !Shop", "The projects given are all excluded.")]
    [InlineData("tests/None.Tests src/Shop", "None.Tests.csproj is a test project that references no project to mutate.")]
    public void Says_what_is_wrong(string given, string expected)
    {
        MarkedTests("None.Tests");

        Assert.Equal((null, expected), Read(new MutateConfig(), [.. given.Split(' ').SelectMany(g => new[] { "--project", g })]));
    }

    [Theory]
    [InlineData("tests/**", "All.Tests.csproj Shop.Tests.csproj", null)]
    [InlineData("tests/All.Tests", "All.Tests.csproj", null)]
    [InlineData("tests/** !All.*", "Shop.Tests.csproj", null)]
    // The build says that it is not there.
    [InlineData("nowhere/A.csproj", "A.csproj", null)]
    [InlineData("src/**", "", "No test project matches 'src/**'.")]
    public void Test_projects_take_folders_and_globs(string given, string expected, string? error)
    {
        IReadOnlyList<string> tests = ProjectSelection.Tests(CommandLine.Parse([.. given.Split(' ').SelectMany(g => new[] { "-t", g })]), new MutateConfig { TestProjects = ["x"] }, _cli.Root, _cli.Root, out string? why);

        tests.ShouldNotBeNull();
        (Names(tests), why).ShouldBe((expected, error));
    }

    [Fact]
    public void Globs_that_take_every_file_of_another_language_do_not_empty_this_one()
    {
        var config = new MutateConfig { Mutate = ["**/*.cs", "**/*.razor", "**/*.ts", "!**/*.g.cs", "Core/*.cs"] };

        string[] Of(string component, params string[] args) => [.. LanguageGlobs.For(component, ["csharp", "fsharp"], CommandLine.Parse(args), config).Config.Mutate];

        Assert.Equal(["**/*.ts", "!**/*.g.cs", "Core/*.cs"], Of("fsharp"));
        Assert.Equal(config.Mutate, Of("csharp"));
        Assert.Equal(["a.fs"], Of("fsharp", "--mutate", "a.fs", "--mutate", "**/*.cs"));
        Assert.Equal(5, config.Mutate.Count);
    }

    [Theory]
    [InlineData("csharp", "cs razor cshtml")]
    [InlineData("fsharp", "fs")]
    [InlineData("js", "js jsx mjs cjs ts tsx mts cts")]
    [InlineData("rust", "rs")]
    [InlineData("go", "go")]
    [InlineData("python", "py")]
    [InlineData("java", "java")]
    [InlineData("cpp", "c cc cpp cxx h hpp s asm")]
    [InlineData("php", "php")]
    public void A_glob_for_every_file_of_a_language_is_for_that_language_alone(string component, string extensions)
    {
        string[] languages = [.. ConfigFiles.Languages.Select(l => l.Component)];
        string[] globs = [.. extensions.Split(' ').Select(e => "**/*." + e)];
        CommandLine given = CommandLine.Parse(["run", "x", .. globs.Append("Main." + extensions.Split(' ')[0]).SelectMany(g => new[] { "--mutate", g })]);

        (CommandLine rest, MutateConfig own) = LanguageGlobs.For(component, languages, given, new MutateConfig());
        MutateConfig other = LanguageGlobs.For(component == "go" ? "php" : "go", languages, given, new MutateConfig()).Config;
        MutateConfig alone = LanguageGlobs.For("ruby", ["ruby"], given, new MutateConfig()).Config;

        Assert.Multiple(
            () => own.Mutate.ShouldBe(given.Values("--mutate")),
            () => alone.Mutate.ShouldBe(given.Values("--mutate")),
            () => other.Mutate.ShouldBe(["Main." + extensions.Split(' ')[0]]),
            () => (rest.Command, rest.Values("--mutate").Count).ShouldBe(("run", 0)),
            () => rest.Positionals.ShouldBe(["x"]));
    }

    [Fact]
    public void Folders_that_hold_no_projects_of_ones_own_are_skipped()
    {
        foreach (string folder in (string[])["bin", "OBJ", "node_modules", "target", "vendor", "venv", "__pycache__", ".git"])
        {
            _cli.Write($"all/{folder}/deep/{folder.Trim('.')}.csproj", "<Project />");
        }

        _cli.Write("all/src/deep/Real.csproj", "<Project />");

        Names(Read(new MutateConfig(), "--project", "all/**").Selection!.Projects).ShouldBe("Real.csproj");
    }

    [Theory]
    [InlineData("../src/B*", "Bills.csproj", "")]
    [InlineData("../tests/All.Tests", "Bills.csproj Shop.csproj", "All.Tests.csproj")]
    [InlineData("../src/Bills", null, "")]
    [InlineData("../tests/Shop.Tests", null, "")]
    public void One_project_in_the_config_can_stand_for_several(string project, string? expected, string tests)
    {
        (ProjectSelection? selection, string? error) = Read(new MutateConfig { Project = project });

        Assert.Multiple(
            () => error.ShouldBeNull(),
            () => (selection is null ? null : Names(selection.Projects)).ShouldBe(expected),
            () => Names(selection?.TestProjects).ShouldBe(tests));
    }

    [Fact]
    public void The_folders_own_project_can_be_a_test_project_of_several()
    {
        string here = _cli.Write("Here.csproj", _cli.Read("tests/All.Tests/All.Tests.csproj").Replace("../../src", "src", StringComparison.Ordinal));

        ProjectSelection? selection = Read(new MutateConfig()).Selection;

        Assert.Multiple(
            () => Names(selection?.Projects).ShouldBe("Bills.csproj Shop.csproj"),
            () => selection!.TestProjects.ShouldBe([here]));
    }

    [Fact]
    public void A_solution_in_the_folder_comes_before_what_the_tests_reference()
    {
        _cli.Write("Shop.slnx", "<Solution />");

        Read(new MutateConfig(), "--test-project", "tests/All.Tests").ShouldBe((null, null));
    }

    [Fact]
    public void A_folder_without_a_project_of_the_language_gives_the_one_it_has()
    {
        ProjectSelection? selection = ProjectSelection.Read(CommandLine.Parse(["--project", "src/Bills", "--project", "web"]), new MutateConfig(), _cli.Root, _cli.Root, out _, "js");

        Names(selection?.Projects).ShouldBe("Bills.csproj package.json");
    }

    [Theory]
    [InlineData(null, "a.csproj", true)]
    [InlineData(null, "a.csproj b.csproj", false)]
    [InlineData("A.slnx", "a.csproj", false)]
    [InlineData("A.slnx", "", true)]
    public void One_project_or_one_whole_solution_is_a_single_run(string? solution, string projects, bool expected) =>
        new ProjectSelection(solution, projects.Split(' ', StringSplitOptions.RemoveEmptyEntries), []).IsSingle.ShouldBe(expected);

    [Theory]
    [InlineData(null, "a.csproj b.csproj c.fsproj", "csharp fsharp")]
    [InlineData("A.slnx", "", "csharp")]
    [InlineData("A.slnx", "package.json", "csharp js")]
    [InlineData("A.slnx", "c.fsproj", "fsharp")]
    [InlineData(null, "package.json", "js")]
    public void The_languages_of_a_selection(string? solution, string projects, string expected) =>
        string.Join(' ', new ProjectSelection(solution, projects.Split(' ', StringSplitOptions.RemoveEmptyEntries), []).Components).ShouldBe(expected);

    [Fact]
    public async Task Settings_name_test_projects_once()
    {
        _cli.Write("mutate.json", """{ "projects": ["tests/All.Tests", "tests/Shop.Tests"], "languages": { "fsharp": { "projects": ["src/Tax", "tests/Tax.Tests"] } } }""");
        _cli.Write("tests/Tax.Tests/Tax.Tests.fsproj", """<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><ItemGroup><ProjectReference Include="../../src/Tax/Tax.fsproj" /></ItemGroup></Project>""");
        ConfigFiles files = await ConfigFiles.ReadAsync(_cli.Root, null, TestContext.Current.CancellationToken);

        ProjectSelection? selection = ProjectSelection.ReadSettings(files, out _);

        Assert.Multiple(
            () => Names(selection?.Projects).ShouldBe("Bills.csproj Shop.csproj Tax.fsproj"),
            () => Names(selection?.TestProjects).ShouldBe("All.Tests.csproj Shop.Tests.csproj Tax.Tests.fsproj"));
    }

    /// <summary>The projects that settings files name, with the language of each part.</summary>
    [Theory]
    [InlineData("""{ "projects": ["cs", "web"] }""", "cs/Shop.csproj web/package.json")]
    [InlineData("""{ "projects": ["cs", "web"], "languages": { "csharp": { "projects": ["more/*"] } } }""", "web/package.json more/A.csproj more/B.csproj")]
    [InlineData("""{ "project": "cs", "languages": { "javascript": { "project": "web" } } }""", "cs/Shop.csproj web/package.json")]
    [InlineData("""{ "solution": "All.slnx", "languages": { "javascript": { "project": "web" } } }""", "All.slnx web/package.json")]
    [InlineData("""{ "solution": "All.slnx", "languages": { "fsharp": { "project": "fs" } } }""", "All.slnx cs/Shop.csproj fs/Tax.fsproj")]
    [InlineData("""{ "solution": "All.slnx", "languages": { "fsharp": { "project": "other" } } }""", "cs/Shop.csproj other/Other.fsproj")]
    [InlineData("""{ "solution": "All.slnx", "languages": { "fsharp": { "projects": ["fs", "other"] } } }""", "cs/Shop.csproj fs/Tax.fsproj other/Other.fsproj")]
    [InlineData("""{ "solution": "All.slnx", "projects": ["web"], "languages": { "fsharp": { "project": "fs" } } }""", "All.slnx web/package.json cs/Shop.csproj fs/Tax.fsproj")]
    [InlineData("""{ "solution": "All.slnx", "projects": ["more/A.csproj"], "languages": { "fsharp": { "project": "fs" } } }""", "All.slnx more/A.csproj fs/Tax.fsproj")]
    [InlineData("""{ "languages": { "csharp": { "solution": "All.slnx" }, "javascript": { "project": "web" } } }""", "All.slnx web/package.json")]
    [InlineData("""{ "solution": "All.slnx", "languages": { "csharp": { "project": "more/A.csproj" }, "go": { "project": "go" } } }""", "more/A.csproj go/go.mod")]
    [InlineData("""{ "languages": { "csharp": { "project": "both" }, "fsharp": { "project": "both" } } }""", "both/C.csproj both/F.fsproj")]
    [InlineData("""{ "projects": ["nowhere", "cs"] }""", "Project not found: ~/nowhere")]
    [InlineData("""{ "solution": "Broken.slnx", "languages": { "fsharp": { "project": "fs" } } }""", "fs/Tax.fsproj")]
    [InlineData("""{ "solution": "Missing.slnx", "languages": { "fsharp": { "project": "fs" } } }""", "fs/Tax.fsproj")]
    [InlineData("""{ "solution": "Folder.slnx", "languages": { "fsharp": { "project": "fs" } } }""", "fs/Tax.fsproj")]
    [InlineData("""{ "languages": { "csharp": { "project": "nowhere" }, "fsharp": { "project": "fs" } } }""", "Project not found: ~/nowhere")]
    [InlineData("""{ "languages": { "csharp": { "project": "fs/Tax.fsproj" }, "fsharp": { "project": "fs" } } }""", "mutate.json: the settings for csharp name no csharp project.")]
    public async Task Settings_name_projects_for_all_languages_and_for_each(string settings, string expected)
    {
        WriteLanguages();
        _cli.Write("mutate.json", settings);

        ConfigFiles files = await ConfigFiles.ReadAsync(_cli.Root, null, TestContext.Current.CancellationToken);

        files.NamesSeveralProjects.ShouldBeTrue();
        ProjectSelection? selection = ProjectSelection.ReadSettings(files, out string? error);
        (error?.Replace(_cli.Root, "~", StringComparison.Ordinal).Replace('\\', '/') ?? Show(selection!)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("All.slnx", "", "csharp", "All.slnx cs/Shop.csproj")]
    [InlineData("All.slnx", "", "fsharp", "All.slnx fs/Tax.fsproj")]
    [InlineData("All.slnx", "", "js", null)]
    // A whole solution stays one, without the projects of other languages beside it.
    [InlineData("CSharp.slnx", "web/package.json", "csharp", "CSharp.slnx")]
    [InlineData("CSharp.slnx", "web/package.json", "js", "web/package.json")]
    [InlineData("CSharp.slnx", "", "fsharp", null)]
    [InlineData("FSharp.slnx", "", "fsharp", "FSharp.slnx")]
    [InlineData("FSharp.slnx", "", "csharp", null)]
    // The run says that the solution is not there.
    [InlineData("Missing.slnx", "web/package.json", "csharp", "Missing.slnx")]
    [InlineData("Missing.slnx", "", "fsharp", null)]
    [InlineData("All.slnx", "more/A.csproj web/package.json", "csharp", "All.slnx more/A.csproj")]
    [InlineData(null, "more/A.csproj web/package.json", "csharp", "more/A.csproj")]
    [InlineData(null, "more/A.csproj web/package.json", "js", "web/package.json")]
    [InlineData(null, "more/A.csproj web/package.json", "fsharp", null)]
    public void One_language_of_a_selection(string? solution, string projects, string language, string? expected)
    {
        WriteLanguages();
        // A project that is gone, one that is no .NET project and a test project do not count.
        _cli.Write("CSharp.slnx", """<Solution><Project Path="cs/Shop.csproj" /><Project Path="web/package.json" /><Project Path="gone/Gone.fsproj" /><Project Path="tests/All.Tests/All.Tests.csproj" /></Solution>""");
        _cli.Write("FSharp.slnx", """<Solution><Project Path="fs/Tax.fsproj" /><Project Path="tests/All.Tests/All.Tests.csproj" /></Solution>""");
        string test = _cli.PathOf("a.csproj");

        ProjectSelection? only = new ProjectSelection(solution is null ? null : _cli.PathOf(solution), [.. projects.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => _cli.PathOf(p.Split('/')))], [test]).Only(language);

        Assert.Multiple(
            () => (only is null ? null : Show(only)).ShouldBe(expected),
            () => (only?.TestProjects ?? []).ShouldBe(expected is null || language == "js" ? [] : [test]));
    }

    [Theory]
    [InlineData("--language", "go", "None of the projects given is go.", "--project", "more/*")]
    [InlineData("--language", "go", "cs is csharp, not go.", "--project", "go", "--project", "cs")]
    public async Task A_language_that_none_of_the_projects_has_is_a_usage_error(string option, string language, string message, params string[] args)
    {
        WriteLanguages();

        Assert.Equal((CliApp.UsageError, "", message + "\n"), await _cli.RunAsync([option, language, .. args]));
    }

    [Fact]
    public async Task A_language_picks_its_projects_out_of_those_given()
    {
        WriteLanguages();

        (int exit, _, string error) = await _cli.RunAsync("--language", "fsharp", "--project", "both/*", "--no-test", "--reporter", "json");

        (exit, error).ShouldBe((CliApp.Success, ""));
        (await ReadReportAsync()).Projects.Select(p => Path.GetRelativePath(_cli.Root, p.Path).Replace('\\', '/')).ShouldBe(["both/F.fsproj"]);
    }

    [Fact]
    public async Task Settings_that_name_a_project_that_is_not_there_are_a_usage_error()
    {
        WriteLanguages();
        _cli.Write("mutate.json", """{ "projects": ["nowhere", "web"] }""");

        (await _cli.RunAsync()).ShouldBe((CliApp.UsageError, "", "Project not found: ~/nowhere\n"));
    }

    private async Task<MutationReport> ReadReportAsync()
    {
        await using FileStream stream = File.OpenRead(_cli.PathOf(".mutate", "mutate-report.json"));
        return (await MutationReport.ReadAsync(stream, TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task Compiled_code_and_several_languages_need_a_choice()
    {
        WriteLanguages();
        _cli.Write("mutate.json", """{ "languages": { "csharp": { "project": "cs" }, "rust": { "wasm": ["a.wasm"] } } }""");

        Assert.Equal(
            (CliApp.UsageError, "", "mutate.json names projects in several languages, and compiled code (wasm, native, llvm), which is a run of its own. Pick one language with --language.\n"),
            await _cli.RunAsync());
    }

    private string Show(ProjectSelection selection) =>
        string.Join(' ', (selection.Solution is { } solution ? [solution] : (string[])[]).Concat(selection.Projects).Select(p => Path.GetRelativePath(_cli.Root, p).Replace('\\', '/')));

    private void WriteLanguages()
    {
        foreach (string project in (string[])["cs/Shop.csproj", "fs/Tax.fsproj", "more/A.csproj", "more/B.csproj", "other/Other.fsproj", "both/C.csproj", "both/F.fsproj"])
        {
            _cli.Write(project, "<Project />");
        }

        _cli.Write("web/package.json", "{}");
        _cli.Write("go/go.mod", "module shop");
        _cli.Write("Broken.slnx", "<Solution>");
        Directory.CreateDirectory(_cli.PathOf("Folder.slnx")); // cannot be read as a file
        _cli.Write("All.slnx", """<Solution><Project Path="cs/Shop.csproj" /><Project Path="fs/Tax.fsproj" /></Solution>""");
    }

    [Fact]
    public void Test_projects_that_match_nothing_give_none()
    {
        IReadOnlyList<string> found = ProjectSelection.Tests(CommandLine.Parse(["--test-project", "none/**"]), new MutateConfig(), _cli.Root, _cli.Root, out string? error);

        Assert.Multiple(
            () => found.ShouldBeEmpty(),
            () => error.ShouldBe("No test project matches 'none/**'."));
    }
}
