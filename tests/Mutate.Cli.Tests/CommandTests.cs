using MutateNet.Cpp;
using MutateNet.Testing;
using MutateNet.Tree;
using System.Text.Json;
using MutateNet.Core;
using MutateNet.CSharp;

namespace MutateNet.Cli.Tests;

/// <summary>The commands besides a run: help, version, list-mutators, init and migrate.</summary>
public sealed class CommandTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    [Theory]
    [InlineData("--help")]
    [InlineData("help")]
    [InlineData("init", "-h")]
    [InlineData("--what", "-?")]
    public async Task Help_names_the_command_the_defaults_and_the_exit_codes(params string[] args)
    {
        (int exit, string output, string error) = await _box.RunAsync(args);

        Assert.Equal((0, ""), (exit, error));
        Assert.StartsWith("""
            mutate.net V: mutation testing for .NET (C#, F#), JavaScript/TypeScript, Rust, Go, Python,
            and (experimental) Java, C, C++, assembly and PHP

            Usage: mutate [command] [options]

            Commands:

            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        Assert.Contains("at most n mutants, survivors first (default: 10).", output, StringComparison.Ordinal);
        Assert.Contains("""
            Exit codes:
              0  success
              1  the run failed (project did not load or build, tests fail without mutants, a project failed)
              2  bad arguments or config
            """.ReplaceLineEndings("\n"), output, StringComparison.Ordinal);
        Assert.EndsWith("Composer's vendor folder and PHPUnit 9 or later.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Version_prints_only_the_version() => Assert.Equal((0, "V\n", ""), await _box.RunAsync("--version", "--what"));

    [Fact]
    public async Task Bad_arguments_are_listed_with_where_to_look() =>
        Assert.Equal((2, "", "Unknown option --what.\nOption --project needs a value.\nRun 'mutate --help' for usage.\n"), await _box.RunAsync("--what", "--project"));

    [Fact]
    public async Task List_mutators_prints_a_table_and_for_csharp_the_equivalent_filters()
    {
        _box.Module.Mutators =
        [
            new MutatorDescriptor("rel.lt-to-le", "rel", "< to <="),
            new MutatorDescriptor("switch.arm", "switch", "drop an arm") { Profile = MutatorProfile.Strong },
            new MutatorDescriptor("property.x", "property", "for properties") { NeedsTestLibrary = true },
        ];

        (int exit, string output, string error) = await _box.RunAsync("list-mutators");

        Assert.Equal((0, ""), (exit, error));
        string[] lines = output.Split('\n');
        Assert.Equal(
            [
                $"rel.lt-to-le  default  {MutationLevels.Of(_box.Module.Mutators[0]),-8}  < to <=",
                $"switch.arm    strong   {MutationLevels.Of(_box.Module.Mutators[1]),-8}  drop an arm",
                "property.x    tests    tests     for properties",
                "",
                "Equivalent-mutant filters (mutants they match are not placed; --keep-equivalent or --disable-equivalent-filter <id> keeps them):",
            ],
            lines[..5]);
        IReadOnlyList<MutatorDescriptor> filters = MutationEngine.EquivalentFilters;
        int width = filters.Max(f => f.Id.Length);
        Assert.Equal([.. filters.Select(f => $"{f.Id.PadRight(width)}  {f.Description}"), ""], lines[5..]);
        Assert.Equal(new DotnetModuleOptions(new Dictionary<string, string>()).ToString(), _box.ModuleOptions.Single().ToString());
    }

    [Fact]
    public async Task List_mutators_leaves_out_what_a_profile_or_level_does_not_run()
    {
        _box.Module.Mutators =
        [
            new MutatorDescriptor("rel.lt-to-le", "rel", "a"),
            new MutatorDescriptor("switch.arm", "switch", "b") { Profile = MutatorProfile.Strong },
            new MutatorDescriptor("const.n", "const", "c") { Profile = MutatorProfile.All },
            new MutatorDescriptor("property.x", "property", "d") { NeedsTestLibrary = true },
        ];

        async Task<string> ListAsync(params string[] args) =>
            string.Join(' ', (await _box.RunAsync(["list-mutators", "--language", "fsharp", .. args])).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')[0]));

        _box.Host = _box.Host with { FSharp = _ => _box.Module };
        Assert.Equal("rel.lt-to-le", await ListAsync("--mutator-profile", "default"));
        Assert.Equal("rel.lt-to-le switch.arm", await ListAsync("--mutator-profile", "strong"));
        Assert.Equal("rel.lt-to-le switch.arm const.n", await ListAsync("--mutator-profile", "all"));
        Assert.Equal("rel.lt-to-le switch.arm const.n property.x", await ListAsync());
        Assert.Equal("rel.lt-to-le switch.arm const.n", await ListAsync("--mutation-level", "Complete"));
        Assert.Equal("rel.lt-to-le switch.arm", await ListAsync("--mutation-level", "Advanced"));
    }

    [Theory]
    [InlineData("cobol", 2, "Unknown language 'cobol'. Use csharp, fsharp, javascript, java, cpp, assembly, php, rust, go, python, wasm, native or llvm.")]
    [InlineData("python", 1, "No python here.")]
    [InlineData("js", 1, "No Node.js here.")]
    [InlineData("rust", 1, "No cargo here.")]
    [InlineData("go", 1, "No go here.")]
    [InlineData("wasm", 1, "No WebAssembly engine here.")]
    [InlineData("java", 1, "No Java here.")]
    [InlineData("cpp", 1, "No CMake here.")]
    [InlineData("assembly", 1, "No CMake here.")]
    [InlineData("php", 1, "No PHP here.")]
    [InlineData("native", 1, "No machine code engine here.")]
    [InlineData("llvm", 1, "No LLVM IR engine here.")]
    public async Task List_mutators_says_why_a_language_has_none(string language, int exit, string message) =>
        Assert.Equal((exit, "", message + "\n"), await _box.RunAsync("list-mutators", "--language", language));

    [Theory]
    [InlineData("assembly")]
    [InlineData("ASM")]
    [InlineData("nasm")]
    public async Task List_mutators_keeps_those_of_cpp_and_assembly_apart(string language)
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "rel.lt-to-le\t< to <=\n" });
        _box.Host = _box.Host with { Cpp = () => new CppEngine(new TreeEngine(core.FilePath), "cmake") };

        (_, string cpp, _) = await _box.RunAsync("list-mutators", "--language", "cpp");
        (_, string assembly, _) = await _box.RunAsync("list-mutators", "--language", language);

        Assert.Multiple(
            () => cpp.ShouldContain("rel.lt-to-le", Case.Sensitive),
            () => cpp.ShouldNotContain("asm.", Case.Sensitive),
            () => assembly.ShouldContain("asm.", Case.Sensitive),
            () => assembly.ShouldNotContain("rel.lt-to-le", Case.Sensitive));
    }

    [Fact]
    public async Task List_mutators_checks_the_install_the_profile_and_the_level()
    {
        _box.Module.Mutators = [new MutatorDescriptor("rel.lt-to-le", "rel", "a")];
        Assert.Equal((2, "", "Unknown mutator profile 'loud'. Use default, strong, all.\n"), await _box.RunAsync("list-mutators", "--mutator-profile", "loud"));
        Assert.Equal((2, "", "Unknown mutation level 'loud'. Use Basic, Standard, Advanced, Complete.\n"), await _box.RunAsync("list-mutators", "--mutation-level", "loud"));

        _box.Write("components/core", "Add {0}.");
        Assert.Equal((1, "", "This install of mutate.net has no Go support (component 'go'). Add go.\n"), await _box.RunAsync("list-mutators", "--language", "go"));
    }

    [Fact]
    public async Task List_mutators_passes_the_javascript_engine_on()
    {
        var asked = new List<string?>();
        _box.Host = _box.Host with
        {
            Node = engine =>
            {
                asked.Add(engine);
                throw new InvalidOperationException("no");
            },
        };

        await _box.RunAsync("list-mutators", "--language", "js", "--js-engine", "BABEL");
        await _box.RunAsync("list-mutators", "--language", "js");

        Assert.Equal(["babel", null], asked);
    }

    [Theory]
    [InlineData("Shop.csproj", null, """["**/*.cs"]""")]
    [InlineData("Shop.csproj", "Pages/Index.razor", """["**/*.cs","**/*.razor"]""")]
    [InlineData("Shop.csproj", "Pages/Index.cshtml", """["**/*.cs","**/*.cshtml"]""")]
    [InlineData("Shop.fsproj", null, """["**/*.fs"]""")]
    [InlineData("package.json", null, null)]
    [InlineData("Cargo.toml", null, null)]
    [InlineData("go.mod", null, null)]
    [InlineData("pyproject.toml", null, null)]
    public async Task Init_writes_a_config_for_the_project_in_the_folder(string project, string? other, string? mutate)
    {
        _box.Write(project);
        if (other is not null)
        {
            _box.Write(other);
        }

        Assert.Equal((0, "Wrote ~/mutate.json\n", ""), await _box.RunAsync("init"));

        AssertConfig("mutate.json", $$"""
            {
              "$schema": "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json",
              "project": "{{project}}",
              "output": ".mutate",
              {{(mutate is null ? "" : $"\"mutate\": {mutate},")}}
              "thresholds": { "high": 80, "low": 60, "break": 0 }
            }
            """);
    }

    private void AssertConfig(string path, string expected)
    {
        JsonElement written = JsonElement.Parse(_box.Read(path));
        JsonElement wanted = JsonElement.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted, written), written.ToString());
    }

    [Fact]
    public async Task Init_makes_the_folder_and_names_the_project_from_there()
    {
        _box.Write("src/Shop.csproj");

        Assert.Equal((0, "Wrote ~/build/config/shop.json\n", ""), await _box.RunAsync("init", "--config", "build/config/shop.json", "--project", "src/Shop.csproj"));

        JsonElement config = JsonElement.Parse(_box.Read("build/config/shop.json"));
        Assert.Equal(Path.Combine("..", "..", "src", "Shop.csproj"), config.GetProperty("project").GetString());
    }

    [Fact]
    public async Task Init_without_a_project_leaves_it_out()
    {
        await _box.RunAsync("init");

        JsonElement config = JsonElement.Parse(_box.Read("mutate.json"));
        Assert.False(config.TryGetProperty("project", out _));
        Assert.Equal("""["**/*.cs"]""", JsonSerializer.Serialize(config.GetProperty("mutate"), JsonSerializerOptions.Web).Replace("\\u002B", "+", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("**/*.cs", "src/Shop/Shop.csproj")]
    [InlineData(null, "src/Shop/Shop.csproj", "src/Tax/Tax.fsproj")]
    [InlineData(null, "src/*/*.csproj")]
    public async Task Init_names_one_project_as_such_and_several_as_a_list(string? mutate, params string[] projects)
    {
        // Not the one in the folder.
        _box.Write("Here.csproj");
        _box.Write("src/Shop/Shop.csproj");

        (await _box.RunAsync(["init", .. projects.SelectMany(p => (string[])["--project", p])])).Exit.ShouldBe(CliApp.Success);

        JsonElement config = JsonElement.Parse(_box.Read("mutate.json"));
        string[] listed = config.TryGetProperty("projects", out JsonElement list) ? [.. list.EnumerateArray().Select(p => p.GetString()!.Replace('\\', '/'))] : [];
        string? single = config.TryGetProperty("project", out JsonElement one) ? one.GetString()!.Replace('\\', '/') : null;
        Assert.Multiple(
            () => listed.ShouldBe(mutate is null ? projects : []),
            () => single.ShouldBe(mutate is null ? null : projects[0]),
            () => (config.TryGetProperty("mutate", out JsonElement globs) ? globs[0].GetString() : null).ShouldBe(mutate));
    }

    [Fact]
    public async Task Init_knows_what_FSharp_mutates_without_a_project()
    {
        (await _box.RunAsync("init", "--language", "fsharp")).Exit.ShouldBe(CliApp.Success);

        JsonElement.Parse(_box.Read("mutate.fsharp.json")).GetProperty("mutate")[0].GetString().ShouldBe("**/*.fs");
    }

    [Fact]
    public async Task Init_overwrites_only_when_forced()
    {
        _box.Write("mutate.json", "mine");

        Assert.Equal((1, "", "~/mutate.json already exists. Use --force to overwrite it.\n"), await _box.RunAsync("init"));
        Assert.Equal("mine", _box.Read("mutate.json"));

        Assert.Equal((0, "Wrote ~/mutate.json\n", ""), await _box.RunAsync("init", "--force"));
        Assert.NotEqual("mine", _box.Read("mutate.json"));
    }

    [Theory]
    [InlineData("csharp", "csharp", "Shop.csproj", """, "mutate": ["**/*.cs"]""")]
    [InlineData("F#", "fsharp", "Shop.fsproj", """, "mutate": ["**/*.fs"]""")]
    [InlineData("typescript", "javascript", "package.json", "")]
    public async Task Init_writes_the_file_of_a_language(string language, string name, string project, string mutate)
    {
        _box.Write("Shop.csproj");
        _box.Write("package.json");
        _box.Write(project);
        _box.Write("mutate.json", "mine");

        Assert.Equal((0, $"Wrote ~/mutate.{name}.json\n", ""), await _box.RunAsync("init", "--language", language));

        AssertConfig($"mutate.{name}.json", $$"""
            {
              "$schema": "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.{{name}}.schema.json",
              "project": "{{project}}"{{mutate}}
            }
            """);
        Assert.Equal("mine", _box.Read("mutate.json"));
        Assert.Equal((2, "", "Unknown language 'cobol'. Use csharp, fsharp, javascript, python, go, rust, java, cpp, php.\n"), await _box.RunAsync("init", "--language", "cobol"));
    }

    [Fact]
    public async Task Init_writes_toon_when_the_name_says_so()
    {
        _box.Write("Shop.csproj");

        Assert.Equal((0, "Wrote ~/mutate.toon\n", ""), await _box.RunAsync("init", "--config", "mutate.toon"));

        Assert.Equal("""
            project: Shop.csproj
            output: .mutate
            mutate[1]: **/*.cs
            thresholds:
              high: 80
              low: 60
              break: 0

            """.ReplaceLineEndings("\n"), _box.Read("mutate.toon"));
        Assert.Equal((1, "", "~/mutate.toon already exists. Delete it first: mutate.net reads the JSON or the TOON file, not both.\n"), await _box.RunAsync("init", "--force"));
    }

    [Fact]
    public async Task Init_writes_no_toon_next_to_a_json()
    {
        _box.Write("mutate.json", "{}");

        (await _box.RunAsync("init", "--config", "mutate.toon")).ShouldBe((1, "", "~/mutate.json already exists. Delete it first: mutate.net reads the JSON or the TOON file, not both.\n"));
    }

    private const string Stryker = """{ "stryker-config": { "project": "Shop.csproj" } }""";

    [Fact]
    public async Task Migrate_converts_the_config_in_this_folder()
    {
        _box.Write("stryker-config.json", Stryker);
        _box.Write("Shop.csproj");

        (int exit, string output, string error) = await _box.RunAsync("migrate");

        Assert.Equal((0, """
            stryker-config.json -> ~/mutate.json
            Run 'mutate' from ~. The Stryker files were left as they were.

            """.ReplaceLineEndings("\n"), ""), (exit, output, error));
        Assert.Equal("Shop.csproj", JsonElement.Parse(_box.Read("mutate.json")).GetProperty("project").GetString());
        Assert.Equal(Stryker, _box.Read("stryker-config.json"));
    }

    [Fact]
    public async Task Migrate_goes_through_the_files_of_a_glob_in_order()
    {
        _box.Write("Shop.csproj");
        // Not the order in which Windows lists them.
        string[] names = ["B", "D", "F", "a", "c", "e"];
        foreach (string name in names.Reverse())
        {
            _box.Write($"stryker-{name}.json", Stryker);
        }

        (_, string output, _) = await _box.RunAsync("migrate", "--source", "stryker-*.json", "--dry-run");

        System.Text.RegularExpressions.Regex.Matches(output, @"stryker-(\w)\.json ->").Select(m => m.Groups[1].Value).ShouldBe(names);
    }

    [Fact]
    public async Task Migrate_takes_folders_globs_and_files()
    {
        _box.Write("Shop.csproj");
        _box.Write("one/stryker-config.json", Stryker);
        _box.Write("one/Shop.csproj");
        _box.Write("stryker-config.b.json", Stryker);
        _box.Write("stryker-config.a.json", Stryker);
        _box.Write("other.json", Stryker);

        (int exit, string output, string error) = await _box.RunAsync("migrate", "other.json", "--source", "stryker-config.?.json", "-s", "one");

        Assert.Equal((0, ""), (exit, error));
        Assert.Equal(
            [
                "stryker-config.a.json -> ~/mutate.a.json",
                "stryker-config.b.json -> ~/mutate.b.json",
                "stryker-config.json -> ~/one/mutate.json",
                $"other.json -> ~/{StrykerConfig.TargetFileName("other.json")}",
                "Run 'mutate --config mutate.a.json' from ~. The Stryker files were left as they were.",
            ],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l));
    }

    [Fact]
    public async Task Migrate_writes_to_the_target_with_paths_from_there()
    {
        _box.Write("stryker-config.json", Stryker);
        _box.Write("stryker-config.a.json", Stryker);
        _box.Write("Shop.csproj");

        Assert.Equal((0, "stryker-config.json -> ~/config/shop.JSON\nRun 'mutate --config shop.JSON' from ~/config. The Stryker files were left as they were.\n", ""), await _box.RunAsync("migrate", "--target", "config/shop.JSON"));
        Assert.Equal("../Shop.csproj", JsonElement.Parse(_box.Read("config/shop.JSON")).GetProperty("project").GetString());

        Directory.CreateDirectory(_box.PathOf("folder.json"));
        Assert.Equal((0, "stryker-config.json -> ~/folder.json/mutate.json\nRun 'mutate' from ~/folder.json. The Stryker files were left as they were.\n", ""), await _box.RunAsync("migrate", "--target", "folder.json"));

        (int exit, string output, _) = await _box.RunAsync("migrate", "stryker*.json", "--target", "new");
        Assert.Equal(0, exit);
        Assert.StartsWith("stryker-config.a.json -> ~/new/mutate.a.json\nstryker-config.json -> ~/new/mutate.json\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_overwrites_only_when_forced()
    {
        _box.Write("stryker-config.json", Stryker);
        _box.Write("Shop.csproj");
        _box.Write("mutate.json", "mine");

        Assert.Equal((1, "", "~/mutate.json already exists. Use --force to overwrite it.\n"), await _box.RunAsync("migrate"));
        Assert.Equal("mine", _box.Read("mutate.json"));

        Assert.Equal(0, (await _box.RunAsync("migrate", "--force")).Exit);
        Assert.NotEqual("mine", _box.Read("mutate.json"));
    }

    [Theory]
    [InlineData("~/stryker-config.json not found. Pass the Stryker config with --source <file>.")]
    [InlineData("~/one/stryker-config.json not found. Pass the Stryker config with --source <file>.", "one")]
    [InlineData("No file matches x*.json.", "x*.json")]
    [InlineData("No file matches x?.json.", "x?.json")]
    [InlineData("No file matches none/*.json.", "none/*.json")]
    [InlineData("--target all.json is a file, but there are 2 sources. Give a folder instead.", "a.json", "b.json", "--target", "all.json")]
    [InlineData("--base-path none: no such folder.", "a.json", "--base-path", "none")]
    public async Task Migrate_says_what_is_wrong_with_its_arguments(string message, params string[] args)
    {
        Directory.CreateDirectory(_box.PathOf("one"));
        _box.Write("a.json", Stryker);
        _box.Write("b.json", Stryker);

        Assert.Equal((2, "", message + "\n"), await _box.RunAsync(["migrate", .. args]));
        Assert.Equal(["a.json", "b.json"], Directory.GetFiles(_box.Root).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Migrate_does_not_write_one_file_twice()
    {
        _box.Write("one/stryker-config.json", Stryker);
        _box.Write("two/stryker-config.json", Stryker);

        (int exit, _, string error) = await _box.RunAsync("migrate", "one", "two", "--target", "out");

        Assert.Equal((2, "stryker-config.json would also be written to ~/out/mutate.json; rename it or migrate it on its own with --target.\n"), (exit, error));
    }

    [Fact]
    public async Task Migrate_names_a_file_it_cannot_read()
    {
        _box.Write("bad.json", "{ nope");
        _box.Write("stryker-config.yaml", "stryker-config:");

        (int exit, string output, string error) = await _box.RunAsync("migrate", "bad.json");
        Assert.Equal((1, ""), (exit, output));
        Assert.StartsWith("bad.json: 'n' is an invalid start", error, StringComparison.Ordinal);

        (exit, _, error) = await _box.RunAsync("migrate", "stryker-config.yaml");
        Assert.Equal(1, exit);
        Assert.StartsWith("stryker-config.yaml: Only the JSON form of the Stryker config can be read.", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_hints_at_the_base_path_when_a_path_is_not_found()
    {
        _box.Write("config/stryker-config.json", """{ "stryker-config": { "project": "Shop.csproj", "test-projects": ["tests/Shop.Tests.csproj"] } }""");
        _box.Write("src/tests/Shop.Tests.csproj");
        const string Hint = "  Stryker.NET reads these paths from the folder it runs in. If that was not ~/config, pass it with --base-path <dir>.\n";

        (int exit, string output, _) = await _box.RunAsync("migrate", "config");
        Assert.Equal(0, exit);
        Assert.Contains("  note: ", output, StringComparison.Ordinal);
        Assert.Contains(Hint, output, StringComparison.Ordinal);

        (exit, output, _) = await _box.RunAsync("migrate", "config", "--base-path", "src", "--force");
        Assert.Equal(0, exit);
        Assert.DoesNotContain(Hint, output, StringComparison.Ordinal);
        Assert.Equal("../src/tests/Shop.Tests.csproj", JsonElement.Parse(_box.Read("config/mutate.json")).GetProperty("testProjects")[0].GetString());
    }

    [Fact]
    public async Task Cancelling_and_a_full_disk_are_failures_with_a_message()
    {
        _box.Write("Shop.csproj");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var error = new StringWriter();

        Assert.Equal(1, await CliApp.RunAsync(["init"], "mutate", TextWriter.Null, error, _box.Host, cancelled.Token));
        Assert.Equal("Cancelled." + Environment.NewLine, error.ToString());

        File.Delete(_box.PathOf("mutate.json"));
        _box.WriteShop();
        _box.Module.Build = _ => throw new IOException("No space left on device", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
        (int exit, _, string message) = await _box.RunAsync("--project", "src/Shop/Shop.csproj", "--no-test");
        Assert.Equal((1, """
            Out of disk space: No space left on device
            Free some space on that drive, or point --output ("output" in mutate.json) at a drive with more room.

            """.ReplaceLineEndings("\n")), (exit, message));
    }

    [Fact]
    public async Task Migrate_takes_many_files_in_the_order_of_their_names()
    {
        string[] names = [.. "hcfaebdg".Select(c => $"stryker-config.{c}.json")];
        foreach (string name in names)
        {
            _box.Write(name, Stryker);
        }

        (_, string output, _) = await _box.RunAsync("migrate", "stryker-config.*.json");

        Assert.Equal(names.Order(StringComparer.Ordinal), output.Split('\n').Where(l => l.Contains(" -> ", StringComparison.Ordinal)).Select(l => l.Split(' ')[0]));
        Assert.EndsWith("Run 'mutate --config mutate.a.json' from ~. The Stryker files were left as they were.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_names_the_first_missing_file() =>
        Assert.Equal((2, "", "~/x.json not found. Pass the Stryker config with --source <file>.\n"), await _box.RunAsync("migrate", "x.json", "y.json"));

    [Fact]
    public async Task Migrate_does_not_hint_at_the_base_path_for_other_notes()
    {
        _box.Write("Shop.csproj");
        _box.Write("stryker-config.json", """{ "stryker-config": { "ignore-mutations": ["nothing-we-know"] } }""");

        (_, string output, _) = await _box.RunAsync("migrate");

        Assert.Contains("  note: ignore-mutations: nothing-we-know has no mutate.net counterpart and was dropped.\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("--base-path", output, StringComparison.Ordinal);
    }
}
