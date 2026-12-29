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

    [Theory]
    [InlineData("wasm")]
    [InlineData("native")]
    [InlineData("llvm")]
    public async Task Compiled_files_are_a_target_of_the_language_that_names_them(string key)
    {
        _box.Write("web/package.json");
        _box.Write("mutate.json", $$"""{ "{{key}}": {{Value("shared")}}, "languages": { "javascript": { "project": "web" } } }""");
        ConfigFiles shared = await ReadAsync();
        _box.Write("mutate.json", $$"""{ "languages": { "cpp": { "{{key}}": {{Value("own")}} } } }""");
        ConfigFiles own = await ReadAsync();

        Assert.Multiple(
            () => shared.NamesCompiledFiles.ShouldBeTrue(),
            () => Files(shared.ConfigFor("cpp")).ShouldBe("shared"),
            // It says itself what to mutate.
            () => Files(shared.ConfigFor("js")).ShouldBeNull(),
            () => own.NamesCompiledFiles.ShouldBeTrue(),
            () => own.LanguagesWithTargets.ShouldBe(["cpp"]));

        string Value(string name) => key == "llvm" ? $"\"{name}\"" : $"[\"{name}\"]";
        string? Files(MutateConfig config) => key switch
        {
            "wasm" => config.Wasm.SingleOrDefault(),
            "native" => config.Native.SingleOrDefault(),
            _ => config.Llvm,
        };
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
    [InlineData("cs", "csharp")]
    [InlineData("fs", "fsharp")]
    [InlineData("js", "javascript")]
    [InlineData("ts", "javascript")]
    [InlineData("py", "python")]
    [InlineData("golang", "go")]
    [InlineData("rs", "rust")]
    [InlineData("c", "cpp")]
    [InlineData("c++", "cpp")]
    [InlineData("cxx", "cpp")]
    [InlineData("assembly", "cpp")]
    [InlineData("asm", "cpp")]
    public async Task A_file_with_another_name_of_a_language_is_noted(string other, string name)
    {
        _box.Write($"mutate.{other}.json", "{}");

        (await ReadAsync()).Notes.ShouldBe([$"mutate.{other}.json is not read; the file for that language is mutate.{name}.json."]);
    }

    [Fact]
    public async Task A_top_level_null_is_the_default()
    {
        _box.Write("mutate.json", """{ "native": null, "reporters": null }""");

        MutateConfig config = (await ReadAsync()).ConfigFor(null);

        Assert.Multiple(
            () => config.Native.ShouldBe(new MutateConfig().Native),
            () => config.Reporters.ShouldBe(new MutateConfig().Reporters));
    }

    [Fact]
    public async Task A_file_that_is_not_utf8_is_an_error()
    {
        await File.WriteAllBytesAsync(_box.PathOf("mutate.json"), [.. "{ \"project\": \""u8, 0xFF, .. "\" }"u8], TestContext.Current.CancellationToken);

        (await ErrorAsync()).ShouldStartWith("mutate.json: ", Case.Sensitive);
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
    public void Every_language_has_a_name_and_a_component() =>
        ConfigFiles.Languages.Select(l => (l.Name, l.Component, ConfigFiles.NameOf(l.Component))).ShouldBe(
        [
            ("csharp", "csharp", "csharp"), ("fsharp", "fsharp", "fsharp"), ("javascript", "js", "javascript"), ("python", "python", "python"), ("go", "go", "go"),
            ("rust", "rust", "rust"), ("java", "java", "java"), ("cpp", "cpp", "cpp"), ("php", "php", "php"),
        ]);

    [Theory]
    [InlineData("""{ "project": "a.csproj" }""", "csharp", false)]
    [InlineData("""{ "project": "a.csproj", "languages": { "csharp": { "project": "b.csproj" } } }""", "csharp", false)]
    [InlineData("""{ "project": "a.csproj", "languages": { "go": { "project": "go" } } }""", "go csharp", true)]
    [InlineData("""{ "projects": ["a.csproj"] }""", "", true)]
    [InlineData("""{ "languages": null, "projects": [] }""", "", false)]
    public async Task Knows_the_languages_that_have_something_to_mutate(string settings, string languages, bool several)
    {
        _box.Write("mutate.json", settings);

        ConfigFiles files = await ReadAsync();

        (string.Join(' ', files.TargetLanguages), files.NamesSeveralProjects).ShouldBe((languages, several));
    }

    [Fact]
    public async Task A_language_without_settings_does_not_hide_the_next_one()
    {
        _box.Write("mutate.json", """{ "languages": { "go": null, "csharp": { "concurrency": 3 } }, "nope": 1 }""");

        ConfigFiles files = await ReadAsync();

        Assert.Multiple(
            () => files.ConfigFor("csharp").Concurrency.ShouldBe(3),
            () => files.Notes.ShouldBe(["mutate.json: there is no setting \"nope\", so it has no effect."]));
    }

    [Fact]
    public async Task A_solution_is_for_csharp()
    {
        _box.Write("mutate.json", """{ "solution": "All.slnx" }""");

        ConfigFiles files = await ReadAsync();

        (files.ConfigFor("csharp").Solution, files.ConfigFor("js").Solution, files.SharedTargetLanguage()).ShouldBe(("All.slnx", null, "csharp"));
    }

    [Fact]
    public void Settings_from_elsewhere_name_their_file()
    {
        Assert.Multiple(
            () => ConfigFiles.Of(new MutateConfig { Concurrency = 2 }, _box.Root, _box.PathOf("stryker-config.json")).Names.ShouldBe("stryker-config.json"),
            () => ConfigFiles.Of(new MutateConfig(), _box.Root).Paths.ShouldBeEmpty(),
            () => ConfigFiles.Of(new MutateConfig(), _box.Root).Names.ShouldBe(""));
    }

    [Fact]
    public void The_language_of_a_path()
    {
        _box.Write("both/A.csproj", """<Project><ItemGroup><ProjectReference Include="B.fsproj" /></ItemGroup></Project>""");
        _box.Write("both/B.fsproj", "<Project />");
        _box.Write("go/go.mod");

        string? Of(string path, string? preferred = null) => ConfigFiles.LanguageOf(_box.PathOf(path), preferred);

        Assert.Multiple(
            () => Of("both").ShouldBe("csharp"),
            () => Of("both", "fsharp").ShouldBe("fsharp"),
            () => Of("both", "go").ShouldBe("csharp"),
            () => Of("go", "fsharp").ShouldBe("go"),
            // It references an F# project, but is no test of it.
            () => Of("both/A.csproj").ShouldBe("csharp"),
            () => Of("Any.slnx").ShouldBe("csharp"),
            () => Of("notes.txt").ShouldBeNull());
    }

    [Theory]
    [InlineData("""{ "project": "go" }""", "--project fs/Tax.fsproj", "fsharp")]
    [InlineData("""{ "project": "go" }""", "--solution All.slnx", "csharp")]
    [InlineData("""{ "project": "go" }""", "--project fs/*", null)]
    [InlineData("""{ "project": "go" }""", "--project fs/* --project fs/Tax.fsproj", null)]
    [InlineData("""{ "project": "go" }""", "--project fs --project fs/Tax.fsproj", null)]
    [InlineData("""{ "project": "go" }""", "", "go")]
    [InlineData("""{ "languages": { "go": { "project": "go" } } }""", "", "go")]
    [InlineData("""{ "projects": ["go"] }""", "", null)]
    // Compiled files take the place of the projects; the folder's own project is their source.
    [InlineData("""{ "project": "go" }""", "--wasm a.wasm", "fsharp")]
    [InlineData("""{ "projects": ["go"] }""", "--native a.so", "fsharp")]
    [InlineData("{}", "", "fsharp")]
    [InlineData("{}", "--language fsharp --solution All.slnx", "fsharp")]
    [InlineData("{}", "--language fsharp --project cs", "cs is csharp, not fsharp.")]
    [InlineData("{}", "--language go --solution All.slnx", "All.slnx is csharp, not go.")]
    public async Task The_language_whose_settings_a_run_uses(string settings, string args, string? expected)
    {
        _box.Write("mutate.json", settings);
        _box.Write("Here.fsproj", "<Project />");
        _box.Write("Here.slnx", "<Solution />");
        _box.Write("cs/Shop.csproj", "<Project />");
        _box.Write("fs/Tax.fsproj", "<Project />");
        _box.Write("go/go.mod");

        bool found = CliApp.TrySelectLanguage(Parse(args), await ReadAsync(), _box.Root, out string? language, out string? error);

        (found, error ?? language).ShouldBe((error is null, expected));
    }

    [Theory]
    [InlineData(1, "csharp")]
    [InlineData(2, null)]
    [InlineData(0, null)]
    public async Task One_solution_in_the_folder_says_the_language(int solutions, string? expected)
    {
        for (int i = 0; i < solutions; i++)
        {
            _box.Write($"{i}.slnx", "<Solution />");
        }

        CliApp.TrySelectLanguage(Parse(""), await ReadAsync(), _box.Root, out string? language, out _).ShouldBeTrue();

        language.ShouldBe(expected);
    }

    private static CommandLine Parse(string args) => CommandLine.Parse(["run", .. args.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);

    [Theory]
    [InlineData("--project cs --project fs", "csharp", "csharp fsharp")]
    [InlineData("--project fs --project fs2", "fsharp", "fsharp")]
    [InlineData("--project cs --project go", null, "csharp go")]
    [InlineData("--solution All.slnx --project cs --language csharp", "csharp", "csharp")]
    // One language of a solution that the settings name, from their own folder.
    [InlineData("--language csharp", "csharp", "csharp")]
    public async Task The_language_of_the_projects_given(string args, string? expected, string components)
    {
        WriteProjects("""<Solution><Project Path="cs/Shop.csproj" /><Project Path="fs/Tax.fsproj" /></Solution>""");
        _box.Write("ci/mutate.json", """{ "solution": "../All.slnx" }""");
        ConfigFiles files = await ReadAsync("ci/mutate.json");
        CommandLine commandLine = Parse(args);
        CliApp.TrySelectLanguage(commandLine, files, _box.Root, out string? language, out _).ShouldBeTrue();

        bool selected = CliApp.TrySelectProjects(commandLine, files, _box.Root, ref language, out ProjectSelection? selection, out string? error);

        Assert.Multiple(
            () => (selected, error, language).ShouldBe((true, null, expected)),
            () => string.Join(' ', selection!.Components).ShouldBe(components));
    }

    private void WriteProjects(string solution)
    {
        _box.Write("All.slnx", solution);
        _box.Write("cs/Shop.csproj", "<Project />");
        _box.Write("fs/Tax.fsproj", "<Project />");
        _box.Write("fs2/Vat.fsproj", "<Project />");
        _box.Write("go/go.mod");
    }

    private const string OneFolder = "Compiled code (--wasm, --native, --llvm) is mutated with one --project, the folder with its sources.";

    [Theory]
    [InlineData("""{ "wasm": ["a"] }""", "--project go --project cs", OneFolder)]
    [InlineData("""{ "native": ["a"] }""", "--project go --project cs", OneFolder)]
    [InlineData("""{ "llvm": "a.ll" }""", "--project go --project cs", OneFolder)]
    [InlineData("{}", "--wasm a.wasm --project go/*", OneFolder)]
    [InlineData("""{ "languages": { "go": { "projects": ["go"], "wasm": ["a"] } } }""", "--language go", OneFolder)]
    [InlineData("""{ "languages": { "go": { "projects": ["go"], "wasm": ["a"] } } }""", "--language go --project go", null)]
    [InlineData("""{ "wasm": ["a"] }""", "--project go", null)]
    // One language of several is no choice between them and compiled code.
    [InlineData("""{ "languages": { "csharp": { "project": "cs" }, "rust": { "wasm": ["a"] } } }""", "--language csharp", null)]
    [InlineData("""{ "languages": { "csharp": { "project": "cs" }, "rust": { "wasm": ["a"] } } }""", "--project fs/*", null)]
    [InlineData("""{ "languages": { "csharp": { "project": "cs" }, "rust": { "wasm": ["a"] } } }""", "--solution all.txt", null)]
    public async Task Compiled_code_goes_with_one_folder_of_sources(string settings, string args, string? expected)
    {
        WriteProjects("<Solution />");
        _box.Write("mutate.json", settings);
        ConfigFiles files = await ReadAsync();
        CommandLine commandLine = Parse(args);
        CliApp.TrySelectLanguage(commandLine, files, _box.Root, out string? language, out _).ShouldBeTrue();

        CliApp.TrySelectProjects(commandLine, files, _box.Root, ref language, out _, out string? error).ShouldBe(expected is null);

        error.ShouldBe(expected);
    }

    [Fact]
    public async Task A_run_uses_the_settings_of_its_projects_language()
    {
        _box.Write("cs/Shop.csproj", "<Project />");
        _box.Write("fs/Shop.fsproj", "<Project />");
        _box.Write("cs/Shop.cs");
        _box.Write("fs/Shop.fs");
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

    [Fact]
    public async Task The_solution_of_the_settings_is_next_to_them_for_one_language_too()
    {
        string expected = _box.Write("app/Shop.slnx", "<Solution />");
        _box.Write("Shop.slnx", "<Solution />");
        CommandLine commandLine = CommandLine.Parse(["--language", "csharp"]);
        ConfigFiles files = ConfigFiles.Of(new MutateConfig { Solution = "Shop.slnx" }, _box.PathOf("app"));
        string? language = "csharp";

        CliApp.TrySelectProjects(commandLine, files, _box.Root, ref language, out ProjectSelection? selection, out _).ShouldBeTrue();

        Assert.Multiple(
            () => selection!.Solution.ShouldBe(expected),
            () => selection!.Projects.ShouldBeEmpty(),
            () => selection!.TestProjects.ShouldBeEmpty());
    }

    [Fact]
    public async Task Files_that_cannot_be_read_stop_the_run_and_a_config_that_was_named_is_named()
    {
        using var cli = new CliSandbox();
        string file = cli.Write("mutate.json", "{}");
        cli.Write("src/Shop/Shop.csproj", "<Project />");
        await using FileStream locked = new(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        (int exit, _, string error) = await cli.RunAsync("--project", "src/Shop");
        (int namedExit, _, string named) = await cli.RunAsync("--project", "src/Shop", "--config", "mutate.json");

        Assert.Multiple(
            () => (exit, namedExit).ShouldBe((CliApp.UsageError, CliApp.UsageError)),
            () => error.ShouldNotStartWith(":", Case.Sensitive),
            () => named.ShouldBe("mutate.json: " + error));
    }

    [Fact]
    public async Task A_run_names_all_the_files_it_read()
    {
        using var cli = new CliSandbox();
        cli.Write("mutate.json", "{}");
        cli.Write("mutate.csharp.json", "{}");
        cli.WriteShop();

        (_, string output, _) = await cli.RunAsync("--project", "src/Shop", "--verbose");

        output.Split('\n').ShouldContain("[#]   config: ~/mutate.json, ~/mutate.csharp.json");
    }
}
