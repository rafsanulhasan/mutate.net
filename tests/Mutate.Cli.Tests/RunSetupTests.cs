using System.Globalization;
using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary>What the run command settles before it builds anything: the config file, the project, and options that cannot be.</summary>
public sealed class RunSetupTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public void Dispose() => _cli.Dispose();

    private async Task<string> UsageErrorAsync(params string[] args)
    {
        (int exit, _, string error) = await _cli.RunAsync(args);
        Assert.Equal(CliApp.UsageError, exit);
        Assert.Empty(_cli.Module.Requests);
        return error;
    }

    [Fact]
    public async Task Without_a_project_it_says_how_to_give_one()
    {
        Assert.Equal("No project given and none found. Use --project <path> or --solution <path>.\n", await UsageErrorAsync());
        Assert.Equal("Project not found: ~/x.csproj\n", await UsageErrorAsync("--project", "x.csproj"));
        Assert.Equal("Solution not found: ~/x.slnx\n", await UsageErrorAsync("--solution", "x.slnx"));
        Directory.CreateDirectory(_cli.PathOf("empty"));
        Assert.Equal("No project given and none found. Use --project <path> or --solution <path>.\n", await UsageErrorAsync("--project", "empty"));
    }

    [Theory]
    [InlineData("A.csproj")]
    [InlineData("A.fsproj")]
    [InlineData("package.json")]
    [InlineData("Cargo.toml")]
    [InlineData("go.mod")]
    [InlineData("pyproject.toml")]
    [InlineData("setup.py")]
    public void Finds_the_project_of_a_folder(string file)
    {
        string project = _cli.Write(file);

        Assert.Equal(project, CliApp.FindProject(_cli.Root));
    }

    [Fact]
    public void Looks_for_projects_in_a_fixed_order()
    {
        Assert.Null(CliApp.FindProject(_cli.Root));
        foreach (string file in (string[])["setup.py", "pyproject.toml", "go.mod", "Cargo.toml", "package.json", "A.fsproj", "A.csproj"])
        {
            string project = _cli.Write(file);
            Assert.Equal(project, CliApp.FindProject(_cli.Root));
        }

        _cli.Write("B.csproj");
        Assert.Null(CliApp.FindProject(_cli.Root));
        File.Delete(_cli.PathOf("A.csproj"));
        File.Delete(_cli.PathOf("B.csproj"));
        _cli.Write("B.fsproj");
        Assert.Null(CliApp.FindProject(_cli.Root));
    }

    [Fact]
    public async Task The_project_comes_from_the_folder_the_config_or_a_folder_option()
    {
        string here = _cli.Write("Here.csproj");
        string sub = _cli.Write("sub/Sub.csproj");
        string other = _cli.Write("other/Other.csproj");

        await _cli.RunAsync("--no-test");
        await _cli.RunAsync("--no-test", "--project", "sub");
        _cli.Write("mutate.json", """{ "project": "other/Other.csproj" }""");
        await _cli.RunAsync("--no-test");
        await _cli.RunAsync("--no-test", "--project", "sub/Sub.csproj");

        Assert.Equal([here, sub, other, sub], _cli.Module.Requests.Select(r => r.ProjectPath));
    }

    [Fact]
    public async Task A_config_that_cannot_be_read_is_a_usage_error()
    {
        _cli.Write("mutate.json", "{ \"project\": 1 }");
        Assert.StartsWith("mutate.json: The JSON value could not be converted to System.String.", await UsageErrorAsync(), StringComparison.Ordinal);
        Assert.StartsWith("gone.json: Could not find file '~/gone.json'.", await UsageErrorAsync("--config", "gone.json"), StringComparison.Ordinal);

        _cli.Write("sub/stryker-config.json", "[]");
        Assert.Equal("stryker-config.json: The Stryker config has no \"stryker-config\" object.\n", await UsageErrorAsync("-c", "sub/stryker-config.json"));
        Assert.Equal("stryker.yaml: Only the JSON form of the Stryker config can be read. Convert the YAML file to stryker-config.json first.\n", await UsageErrorAsync("-c", "stryker.yaml"));
    }

    [Fact]
    public async Task A_stryker_config_is_converted_on_the_fly()
    {
        string project = _cli.Write("src/Shop/Shop.csproj", "<Project />");
        _cli.Write("src/Shop/A.cs");
        _cli.Write("stryker-config.json", """{ "stryker-config": { "project": "Shop.csproj", "verbosity": "info", "mutate": ["A.cs"] } }""");

        (int exit, string output, _) = await _cli.RunAsync("--no-test");

        Assert.Equal(CliApp.Success, exit);
        Assert.StartsWith("""
            mutate.net V: using stryker-config.json, converted with its paths from ~, as Stryker.NET reads them ('mutate migrate --source stryker-config.json' writes it as mutate.json)
              note: verbosity: Dropped.

            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        MutationBuildRequest request = Assert.Single(_cli.Module.Requests);
        Assert.Equal((project, _cli.PathOf(".mutate")), (request.ProjectPath, request.OutputDirectory));
        Assert.Equal(["A.cs"], request.Filter.IncludeFiles);
    }

    [Fact]
    public async Task A_stryker_config_elsewhere_is_read_from_the_current_folder()
    {
        string project = _cli.Write("src/Shop/Shop.csproj", "<Project />");
        _cli.Write("ci/stryker-config.shop.json", """{ "stryker-config": { "project": "Shop.csproj" } }""");

        (_, string output, _) = await _cli.RunAsync("--no-test", "--config", "ci/stryker-config.shop.json");

        Assert.StartsWith("mutate.net V: using stryker-config.shop.json, converted with its paths from ~, as Stryker.NET reads them ('mutate migrate --source ci/stryker-config.shop.json --base-path .' writes it as mutate.shop.json)\n", output, StringComparison.Ordinal);
        Assert.Equal((project, _cli.PathOf(".mutate")), (_cli.Module.Requests[0].ProjectPath, _cli.Module.Requests[0].OutputDirectory));
    }

    [Fact]
    public async Task A_mutate_json_wins_over_a_stryker_config()
    {
        _cli.Write("A.csproj");
        _cli.Write("mutate.json", """{ "mutate": ["B.cs"] }""");
        _cli.Write("stryker-config.json", "broken");

        await _cli.RunAsync("--no-test");

        Assert.Equal(["B.cs"], Assert.Single(_cli.Module.Requests).Filter.IncludeFiles);
    }

    [Theory]
    [InlineData("Unknown test runner 'ava'. Use vitest, jest, mocha, jasmine, karma, cucumber, tap or command.", "--test-runner", "ava")]
    [InlineData("Unknown JavaScript engine 'swc'. Use rust or babel.", "--js-engine", "SWC")]
    [InlineData("Unknown checker 'flow'. Use typescript or none.", "--checker", "Flow")]
    [InlineData("Unknown IL mutation mode 'some'. Use off, generated or all.", "--il", "Some")]
    [InlineData("Unknown bytecode mutation mode 'some'. Use off, generated or all.", "--bytecode", "Some")]
    [InlineData("Unknown Python coverage mode 'trace'. Use switch or monitoring.", "--python-coverage", "Trace")]
    [InlineData("--concurrency must be at least 1, --timeout-factor above 0, --timeout-ms and --hit-limit-factor at least 0.", "--concurrency", "0")]
    public async Task Unknown_values_are_usage_errors(string message, params string[] option)
    {
        _cli.Write("A.csproj");

        Assert.Equal(message + "\n", await UsageErrorAsync([.. option, "--no-test"]));
    }

    [Theory]
    [InlineData("Unknown test runner 'ava'. Use vitest, jest, mocha, jasmine, karma, cucumber, tap or command.", "testRunner", "Ava")]
    [InlineData("Unknown JavaScript engine 'swc'. Use rust or babel.", "jsEngine", "swc")]
    [InlineData("Unknown checker 'flow'. Use typescript or none.", "checker", "flow")]
    [InlineData("Unknown IL mutation mode 'some'. Use off, generated or all.", "ilMutation", "some")]
    [InlineData("Unknown bytecode mutation mode 'some'. Use off, generated or all.", "bytecodeMutation", "some")]
    [InlineData("Unknown Python coverage mode 'trace'. Use switch or monitoring.", "pythonCoverage", "trace")]
    public async Task Unknown_values_in_the_config_are_usage_errors(string message, string key, string value)
    {
        _cli.Write("A.csproj");
        _cli.Write("mutate.json", $"{{ \"{key}\": \"{value}\" }}");

        Assert.Equal(message + "\n", await UsageErrorAsync("--no-test"));
    }

    [Theory]
    [InlineData("--js-engine", "Babel")]
    [InlineData("--js-engine", "rust")]
    [InlineData("--checker", "NONE")]
    [InlineData("--python-coverage", "Switch")]
    [InlineData("--python-coverage", "monitoring")]
    [InlineData("--test-runner", "Jest")]
    [InlineData("--il", "off")]
    [InlineData("--bytecode", "All")]
    public async Task Values_for_other_languages_are_accepted_in_any_case(string option, string value)
    {
        _cli.Write("A.csproj");

        (int exit, string output, _) = await _cli.RunAsync("--no-test", option, value);

        Assert.Equal(CliApp.Success, exit);
        Assert.DoesNotContain("note:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_typescript_checker_is_noted_as_unused_on_other_languages()
    {
        _cli.Write("A.csproj");

        foreach (string[] option in (string[][])[["--ts-checker"], ["--checker", "TypeScript"]])
        {
            (int exit, string output, _) = await _cli.RunAsync(["--no-test", .. option]);
            Assert.Equal(CliApp.Success, exit);
            Assert.StartsWith("note: the TypeScript checker applies to JavaScript/TypeScript projects only.\n", output, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("A.csproj", "csharp", "C# support")]
    [InlineData("A.fsproj", "fsharp", "F# support")]
    [InlineData("package.json", "js", "JavaScript/TypeScript support")]
    [InlineData("Cargo.toml", "rust", "Rust support")]
    [InlineData("go.mod", "go", "Go support")]
    [InlineData("setup.py", "python", "Python support")]
    public async Task A_language_that_is_not_installed_ends_the_run(string project, string component, string name)
    {
        _cli.Write(project);
        _cli.Write("components/core", "Add it with setup {0}.\n");

        (int exit, string output, string error) = await _cli.RunAsync("--no-test");

        Assert.Equal((CliApp.Failure, ""), (exit, output));
        Assert.Equal($"This install of mutate.net has no {name} (component '{component}'). Add it with setup {component}.\n", error);
    }

    [Fact]
    public async Task A_test_runner_checker_or_test_platform_that_is_not_installed_ends_the_run()
    {
        _cli.Write("components/core", "Add {0}.");
        _cli.Write("components/js");
        _cli.Write("components/csharp");
        _cli.Write("components/reporter-html");
        _cli.Write("js/package.json", "{}");
        _cli.WriteShop();

        Assert.Equal((CliApp.Failure, "", "This install of mutate.net has no Mocha support (component 'js-framework-mocha'). Add js-framework-mocha.\n"), await _cli.RunAsync("--project", "js", "--test-runner", "mocha"));
        Assert.Equal((CliApp.Failure, "", "This install of mutate.net has no support for other test commands (component 'js-runner-command'). Add js-runner-command.\n"), await _cli.RunAsync("--project", "js", "--test-command", "npm run t"));
        Assert.Equal((CliApp.Failure, "", "This install of mutate.net has no TypeScript checker (component 'tool-ts-checker'). Add tool-ts-checker.\n"), await _cli.RunAsync("--project", "js", "--ts-checker"));
        (int exit, _, string error) = await _cli.RunAsync("--project", "src/Shop/Shop.csproj");
        Assert.Equal((CliApp.Failure, "Shop.Tests.dll: This install of mutate.net has no Microsoft.Testing.Platform support (component 'dotnet-runner-mtp'). Add dotnet-runner-mtp.\n"), (exit, error));
        Assert.Empty(_cli.Module.Requests);
        // The runner of a JavaScript project says nothing about a C# one.
        _cli.Write("components/dotnet-runner-mtp");
        Assert.Equal(CliApp.Success, (await _cli.RunAsync("--project", "src/Shop/Shop.csproj", "--test-runner", "mocha")).Exit);
    }

    [Fact]
    public async Task Tools_that_are_not_found_end_the_run_with_their_message()
    {
        foreach ((string file, string message) in ((string, string)[])[("package.json", "No Node.js here."), ("Cargo.toml", "No cargo here."), ("go.mod", "No go here."), ("setup.py", "No python here."), ("pom.xml", "No Java here."), ("build.gradle.kts", "No Java here."), ("CMakeLists.txt", "No CMake here."), ("composer.json", "No PHP here.")])
        {
            string project = _cli.Write(file, "{}");
            Assert.Equal((CliApp.Failure, "", message + "\n"), await _cli.RunAsync("--project", project));
        }
    }

    [Fact]
    public async Task An_fsharp_project_is_built_by_its_own_module_with_the_tests_of_dotnet()
    {
        _cli.Write("src/Shop/Shop.fsproj", "<Project />");
        _cli.Write("tests/Shop.Tests/Shop.Tests.fsproj", """<Project><ItemGroup><ProjectReference Include="../../src/Shop/Shop.fsproj" /></ItemGroup></Project>""");
        _cli.Write("tests/Shop.Tests/Tests.fs", "open CsCheck");

        (int exit, string output, _) = await _cli.RunAsync("--project", "src/Shop/Shop.fsproj", "--property", "A=B");

        Assert.Equal(CliApp.Success, exit);
        // The property.* mutators are C#'s.
        Assert.DoesNotContain("property.*", output, StringComparison.Ordinal);
        Assert.Equal("B", Assert.Single(_cli.ModuleOptions).Properties["A"]);
        Assert.Equal(8, Assert.Single(_cli.RunnerOptions).Concurrency);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("""<PackageReference Include="Microsoft.Playwright" />""", true)]
    public async Task FSharp_tests_with_a_browser_get_longer(string reference, bool longer)
    {
        _cli.Write("src/Shop/Shop.fsproj", "<Project />");
        _cli.Write("tests/Shop.Tests/Shop.Tests.fsproj", $"""<Project><ItemGroup><ProjectReference Include="../../src/Shop/Shop.fsproj" />{reference}</ItemGroup></Project>""");

        (int exit, string output, _) = await _cli.RunAsync("--project", "src/Shop/Shop.fsproj", "--no-result-cache");

        TimeSpan limit = CliApp.ParseRunOptions(CommandLine.Parse([]), new MutateConfig(), _cli.Root, out _)!.ForRun(false, null, null, null, new RunCompletion(), browserTests: true).TimeoutBase;
        Assert.Multiple(
            () => exit.ShouldBe(CliApp.Success),
            () => output.ShouldNotContain("tests found"),
            () => _cli.RunnerOptions.ShouldHaveSingleItem().HitCountsVary.ShouldBe(longer),
            () => _cli.Runner.Runs.ShouldAllBe(r => r.Timeout >= limit == longer));
    }

    [Fact]
    public async Task An_empty_config_sets_nothing()
    {
        Assert.Null((await MutateConfig.ReadAsync(_cli.Write("null.json", "null"), TestContext.Current.CancellationToken)).Project);
    }
}
