using MutateNet.Core;

namespace MutateNet.Cli.Tests;

/// <summary>mutate.json, its parts for single languages, the languages' own files, and the same in TOON.</summary>
public sealed class ConfigFilesTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    private Task<ConfigFiles> ReadAsync(string? file = null) =>
        ConfigFiles.ReadAsync(_box.Root, file is null ? null : _box.PathOf(file), TestContext.Current.CancellationToken);

    private async Task<string> ErrorAsync(string? file = null) =>
        _box.Plain((await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(file))).Message);

    [Fact]
    public async Task A_languages_file_wins_over_its_part_and_that_over_the_top_level()
    {
        _box.Write("mutate.json", """
            {
              // for every language
              "concurrency": 2, "timeoutMs": 100, "testStages": 1,
              "languages": { "csharp": { "timeoutMs": 200, "testStages": 2 }, "javascript": { "testRunner": "jest" } },
            }
            """);
        _box.Write("mutate.csharp.json", """{ "testStages": 3 }""");

        ConfigFiles files = await ReadAsync();

        MutateConfig csharp = files.ConfigFor("csharp");
        Assert.Equal((2, 200, 3, null), (csharp.Concurrency, csharp.TimeoutMs, csharp.TestStages, csharp.TestRunner));
        MutateConfig js = files.ConfigFor("js");
        Assert.Equal((2, 100, 1, "jest"), (js.Concurrency, js.TimeoutMs, js.TestStages, js.TestRunner));
        MutateConfig shared = files.ConfigFor(null);
        Assert.Equal((2, 100, 1, null), (shared.Concurrency, shared.TimeoutMs, shared.TestStages, shared.TestRunner));
        Assert.Equal("mutate.json, mutate.csharp.json", files.Names);
        Assert.Empty(files.Notes);
    }

    [Fact]
    public async Task Lists_replace_objects_merge_and_null_brings_the_default_back()
    {
        _box.Write("mutate.json", """{ "mutate": ["a", "b"], "reporters": ["pdf"], "since": "main", "thresholds": { "high": 90, "break": 50 }, "msBuildProperties": { "A": "1", "B": "1" } }""");
        _box.Write("mutate.csharp.json", """{ "mutate": ["c"], "reporters": [], "since": null, "thresholds": { "break": 70 }, "msBuildProperties": { "B": "2" } }""");

        MutateConfig config = (await ReadAsync()).ConfigFor("csharp");

        Assert.Equal(["c"], config.Mutate);
        Assert.Empty(config.Reporters);
        Assert.Null(config.Since);
        Assert.Equal((90d, null, 70d), (config.Thresholds!.High, config.Thresholds.Low, config.Thresholds.Break));
        Assert.Equal(new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" }, config.MSBuildProperties);
    }

    [Theory]
    [InlineData("""{ "mutationLevel": "Basic" }""", """{ "mutatorProfile": "strong" }""", "strong", null, null, null)]
    [InlineData("""{ "mutatorProfile": "strong" }""", """{ "mutationLevel": "Basic" }""", null, "Basic", null, null)]
    [InlineData("""{ "project": "A.csproj" }""", """{ "solution": "B.sln" }""", null, null, null, "B.sln")]
    [InlineData("""{ "solution": "B.sln" }""", """{ "project": "A.csproj" }""", null, null, "A.csproj", null)]
    public async Task A_setting_unsets_the_one_it_takes_the_place_of(string shared, string csharp, string? profile, string? level, string? project, string? solution)
    {
        _box.Write("mutate.json", shared);
        _box.Write("mutate.csharp.json", csharp);

        MutateConfig config = (await ReadAsync()).ConfigFor("csharp");

        Assert.Equal((profile, level, project, solution), (config.MutatorProfile, config.MutationLevel, config.Project, config.Solution));
    }

    [Fact]
    public async Task A_project_of_another_language_is_not_inherited()
    {
        _box.Write("web/package.json");
        _box.Write("mutate.json", """{ "project": "src/Shop.csproj", "native": ["x"], "languages": { "javascript": { "project": "web" } } }""");

        ConfigFiles files = await ReadAsync();

        Assert.Equal("src/Shop.csproj", files.ConfigFor("csharp").Project);
        Assert.Null(files.ConfigFor("go").Project);
        Assert.Equal(["x"], files.ConfigFor("go").Native);
        Assert.Equal("web", files.ConfigFor("js").Project);
        Assert.Empty(files.ConfigFor("js").Native);
        Assert.Equal(["js"], files.LanguagesWithTargets);
        Assert.Equal("csharp", files.SharedTargetLanguage());
    }

    [Fact]
    public async Task Toon_files_say_the_same_as_json_files()
    {
        _box.Write("mutate.toon", """
            # settings for every language
            concurrency: 4
            reporters[2]: json,toon
            thresholds:
              high: 90
              break: 50.5
            languages:
              csharp:
                project: src/Shop/Shop.csproj
                excludeMutators[1]: string.*
                keepEquivalent: true
              javascript:
                testNodeArgs[1]: "--import tsx"
            """);
        _box.Write("mutate.csharp.toon", "timeoutMs: 100\npropertySeed: random\n");

        ConfigFiles files = await ReadAsync();

        MutateConfig csharp = files.ConfigFor("csharp");
        Assert.Equal((4, 100, true, "src/Shop/Shop.csproj"), (csharp.Concurrency, csharp.TimeoutMs, csharp.KeepEquivalent, csharp.Project));
        Assert.Equal((90d, 50.5), (csharp.Thresholds!.High, csharp.Thresholds.Break));
        Assert.Equal(["json", "toon"], csharp.Reporters);
        Assert.Equal(["string.*"], csharp.ExcludeMutators);
        Assert.Equal("random", csharp.PropertySeed.ToString());
        Assert.Equal(["--import tsx"], files.ConfigFor("js").TestNodeArgs);
        Assert.Empty(files.Notes);
    }

    [Fact]
    public async Task A_json_file_and_a_toon_file_go_together_but_not_two_of_the_same_name()
    {
        _box.Write("mutate.json", """{ "concurrency": 2 }""");
        _box.Write("mutate.go.toon", "timeoutMs: 5");
        MutateConfig go = (await ReadAsync()).ConfigFor("go");
        Assert.Equal((2, 5), (go.Concurrency, go.TimeoutMs));

        _box.Write("mutate.toon", "concurrency: 3");
        Assert.Equal("~ has both mutate.json and mutate.toon. Keep one of them, or pick one with --config.", await ErrorAsync());
        Assert.Equal(3, (await ReadAsync("mutate.toon")).ConfigFor(null).Concurrency);
    }

    [Fact]
    public async Task A_named_file_stands_alone_unless_it_is_a_mutate_json()
    {
        _box.Write("ci/mutate.json", """{ "concurrency": 2 }""");
        _box.Write("ci/mutate.orders.json", """{ "concurrency": 3 }""");
        _box.Write("ci/x.json", """{ "concurrency": 4 }""");
        _box.Write("ci/mutate.csharp.json", """{ "timeoutMs": 5 }""");

        MutateConfig all = (await ReadAsync("ci/mutate.json")).ConfigFor("csharp");
        Assert.Equal((2, 5), (all.Concurrency, all.TimeoutMs));
        MutateConfig orders = (await ReadAsync("ci/mutate.orders.json")).ConfigFor("csharp");
        Assert.Equal((3, null), (orders.Concurrency, orders.TimeoutMs));
        Assert.Equal(4, (await ReadAsync("ci/x.json")).ConfigFor("csharp").Concurrency);
        ConfigFiles only = await ReadAsync("ci/mutate.csharp.json");
        MutateConfig csharp = only.ConfigFor("csharp");
        Assert.Equal(("csharp", null, 5, _box.PathOf("ci")), (only.OnlyLanguage, csharp.Concurrency, csharp.TimeoutMs, only.BaseDirectory));
    }

    [Fact]
    public async Task Settings_without_effect_are_noted()
    {
        _box.Write("mutate.json", """{ "timeout": 5, "languages": { "python": { "testRunner": "jest", "Concurrency": 2 } } }""");
        _box.Write("mutate.go.json", """{ "languages": {}, "ilMutation": "all" }""");
        _box.Write("mutate.typescript.json", "{}");

        Assert.Equal(
            [
                "mutate.json: there is no setting \"timeout\", so it has no effect.",
                "mutate.json, languages.python: \"testRunner\" is not a setting for python, so it has no effect.",
                "mutate.json, languages.python: there is no setting \"Concurrency\", so it has no effect.",
                "mutate.go.json: there is no setting \"languages\", so it has no effect.",
                "mutate.go.json: \"ilMutation\" is not a setting for go, so it has no effect.",
                "mutate.typescript.json is not read; the file for that language is mutate.javascript.json.",
            ],
            (await ReadAsync()).Notes);
    }

    [Theory]
    [InlineData("mutate.json", """{ "languages": { "typescript": {} } }""", "mutate.json: \"languages\" has no language \"typescript\". Use \"javascript\".")]
    [InlineData("mutate.json", """{ "languages": { "cobol": {} } }""", "mutate.json: \"languages\" has no language \"cobol\". Use csharp, fsharp, javascript, python, go, rust, java, cpp, php.")]
    [InlineData("mutate.json", """{ "languages": { "go": 1 } }""", "mutate.json, languages.go: expected an object with settings.")]
    [InlineData("mutate.json", """{ "languages": ["go"] }""", "mutate.json: \"languages\" must be an object with a part for each language, such as \"csharp\": { ... }.")]
    [InlineData("mutate.json", """{ "languages": { "go": { "concurrency": "x" } } }""", "mutate.json, languages.go: The JSON value could not be converted to System.Nullable`1[System.Int32]. Path: $.concurrency")]
    [InlineData("mutate.go.json", "[]", "mutate.go.json: expected an object with settings.")]
    [InlineData("mutate.toon", "concurrency: 2\nreporters[3]: json,toon", "mutate.toon: line 2: [3] announces 3 item(s), but there are 2.")]
    [InlineData("mutate.toon", "concurrency: two", "mutate.toon: The JSON value could not be converted to System.Nullable`1[System.Int32]. Path: $.concurrency")]
    public async Task An_error_names_the_file_and_the_place(string file, string text, string message)
    {
        _box.Write(file, text);

        Assert.Equal(message, await ErrorAsync());
        Assert.Equal((CliApp.UsageError, "", message + "\n"), await _box.RunAsync());
    }

    [Fact]
    public async Task A_run_uses_the_settings_of_its_projects_language()
    {
        _box.Write("cs/Shop.csproj", "<Project />");
        _box.Write("fs/Shop.fsproj", "<Project />");
        _box.Write("mutate.toon", """
            mutate[1]: "**/*.x"
            languages:
              csharp:
                mutate[1]: "**/*.cs"
              fsharp:
                mutate[1]: "**/*.fs"
            """);
        var filters = new List<string>();
        _box.Module.Build = request =>
        {
            filters.AddRange(request.Filter.IncludeFiles);
            return Fakes.Result(request, "csharp", Fakes.Mutant(1));
        };

        Assert.Equal(CliApp.Success, (await _box.RunAsync("--no-test", "--project", "cs")).Exit);
        Assert.Equal(CliApp.Success, (await _box.RunAsync("--no-test", "--project", "fs/Shop.fsproj")).Exit);

        Assert.Equal(["**/*.cs", "**/*.fs"], filters);
    }

    [Fact]
    public async Task Settings_that_name_projects_in_two_languages_run_both_unless_one_is_picked()
    {
        string cs = _box.Write("cs/Shop.csproj", "<Project />");
        string fs = _box.Write("fs/Tax.fsproj", "<Project />");
        _box.Write("mutate.json", """{ "languages": { "csharp": { "project": "cs" }, "fsharp": { "project": "fs", "excludeMutators": ["arith.*"] } } }""");
        var built = new List<(string, int)>();
        _box.Module.Build = request =>
        {
            built.Add((request.ProjectPath, request.Filter.ExcludeMutators.Count));
            return Fakes.Result(request, "csharp", Fakes.Mutant(request.FirstMutantId));
        };

        Assert.Equal(CliApp.Success, (await _box.RunAsync("--no-test")).Exit);
        Assert.Equal([(cs, 0), (fs, 1)], built);

        built.Clear();
        Assert.Equal(CliApp.Success, (await _box.RunAsync("--no-test", "--language", "C#")).Exit);
        Assert.Equal([(cs, 0)], built);
    }

    [Fact]
    public async Task The_language_option_picks_between_the_projects_of_a_folder()
    {
        _box.Write("Shop.csproj", "<Project />");
        string fsharp = _box.Write("Shop.fsproj", "<Project />");
        string? built = null;
        _box.Module.Build = request =>
        {
            built = request.ProjectPath;
            return Fakes.Result(request, "fsharp", Fakes.Mutant(1));
        };

        Assert.Equal(CliApp.Success, (await _box.RunAsync("--no-test", "--language", "fsharp")).Exit);

        Assert.Equal(fsharp, built);
    }

    [Theory]
    [InlineData("Unknown language 'wasm'. Use csharp, fsharp, javascript, python, go, rust, java, cpp, php.", "--language", "wasm")]
    [InlineData("Shop.csproj is csharp, not go.", "--language", "go", "--project", "Shop.csproj")]
    [InlineData("mutate.go.json has the settings of go, not of rust.", "--language", "rust", "--config", "mutate.go.json")]
    [InlineData("Shop.csproj is csharp, not go.", "--config", "mutate.go.json", "--project", "Shop.csproj")]
    public async Task A_language_that_does_not_fit_is_a_usage_error(string message, params string[] args)
    {
        _box.Write("Shop.csproj", "<Project />");
        _box.Write("mutate.go.json", "{}");

        Assert.Equal((CliApp.UsageError, "", message + "\n"), await _box.RunAsync(args));
    }

    [Fact]
    public async Task A_languages_file_alone_is_enough_and_wins_over_a_stryker_config()
    {
        _box.Write("Shop.csproj", "<Project />");
        _box.Write("stryker-config.json", "broken");
        _box.Write("mutate.csharp.toon", "output: out\ntypo: 1");

        (int exit, string output, _) = await _box.RunAsync("--no-test", "--verbose");

        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("note: mutate.csharp.toon: there is no setting \"typo\", so it has no effect.\n", output, StringComparison.Ordinal);
        Assert.Equal(_box.PathOf("out"), Assert.Single(_box.Module.Requests).OutputDirectory);
    }

    [Fact]
    public async Task A_test_project_stands_for_the_project_it_references()
    {
        _box.WriteShop();
        string test = _box.PathOf("tests", "Shop.Tests", "Shop.Tests.csproj");
        File.WriteAllText(test, """<Project><ItemGroup><PackageReference Include="xunit.v3" /><ProjectReference Include="../../src/Shop/Shop.fsproj" /></ItemGroup></Project>""");

        Assert.Equal("fsharp", ConfigFiles.LanguageOf(test));
        Assert.Null(ConfigFiles.LanguageOf(_box.PathOf("nothing")));
    }

    [Fact]
    public async Task What_migrate_and_init_write_reads_back_the_same_in_both_forms()
    {
        var config = new MutateConfig { Project = "C:\\a b\\Shop.csproj", Mutate = ["!x", "**/*.cs"], TimeBudget = "5m", TimeoutFactor = 1.5, Thresholds = new ThresholdsConfig { Break = 0 }, MSBuildProperties = { ["A.B"] = "true" } };
        foreach (string name in (string[])["a.json", "a.toon"])
        {
            await config.WriteAsync(_box.PathOf(name), TestContext.Current.CancellationToken);
            MutateConfig read = await MutateConfig.ReadAsync(_box.PathOf(name), TestContext.Current.CancellationToken);
            Assert.Equal((config.Project, config.TimeBudget, config.TimeoutFactor, 0d), (read.Project, read.TimeBudget, read.TimeoutFactor, read.Thresholds!.Break));
            Assert.Equal(config.Mutate, read.Mutate);
            Assert.Equal(config.MSBuildProperties, read.MSBuildProperties);
        }
    }
}
