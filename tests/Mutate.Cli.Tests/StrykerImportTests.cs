using System.Text.Json;
using MutateNet.CSharp;

namespace MutateNet.Cli.Tests;

/// <summary>Every setting <see cref="StrykerConfig"/> converts, one by one.</summary>
public sealed class StrykerImportTests : IDisposable
{
    private readonly CliSandbox _box = new();

    public void Dispose() => _box.Dispose();

    /// <summary>The config of an object with these settings, read from the folder.</summary>
    private (MutateConfig Config, string[] Notes) Import(string settings)
    {
        StrykerConfig.ImportResult result = StrykerConfig.Import(JsonElement.Parse($$"""{ "stryker-config": { {{settings}} } }"""), _box.Root);
        return (result.Config, [.. result.Notes.Select(_box.Plain)]);
    }

    private string TestProject(string path, params string[] references) => _box.Write(
        path,
        $"<Project><ItemGroup><PackageReference Include=\"xunit.v3\" />{string.Concat(references.Select(r => $"<ProjectReference Include=\"{Path.GetRelativePath(Path.GetDirectoryName(_box.PathOf(path))!, _box.PathOf(r))}\" />"))}</ItemGroup></Project>");

    [Fact]
    public void An_empty_config_sets_nothing_but_the_schema()
    {
        (MutateConfig config, string[] notes) = Import("");

        Assert.Empty(notes);
        Assert.Equal(JsonSerializer.Serialize(new MutateConfig { Schema = "https://raw.githubusercontent.com/rafsanulhasan/mutate.net/main/schema/mutate.schema.json" }), JsonSerializer.Serialize(config));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{ "stryker-config": 1 }""")]
    [InlineData("""{ "Stryker-Config": [] }""")]
    public void A_file_without_settings_is_refused(string json)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => StrykerConfig.Import(JsonElement.Parse(json), _box.Root));

        Assert.Equal("The Stryker config has no \"stryker-config\" object.", error.Message);
    }

    [Fact]
    public void A_bare_object_and_any_case_are_read()
    {
        StrykerConfig.ImportResult result = StrykerConfig.Import(JsonElement.Parse("""{ "Concurrency": 3 }"""), _box.Root);

        Assert.Equal(3, result.Config.Concurrency);
    }

    [Theory]
    [InlineData("Statement", "statement.*")]
    [InlineData("Remove statement", "statement.*")]
    [InlineData("Remove statements", "statement.*")]
    [InlineData("Arithmetic operators", "arith.*")]
    [InlineData("Block statements", "block.*")]
    [InlineData("Boolean", "bool.*")]
    [InlineData("Logical operators", "logic.* pattern.or-to-and pattern.and-to-or")]
    [InlineData("Assignment statements", "assign.*")]
    [InlineData("Unary operators", "unary.remove-negate unary.plus-to-minus unary.remove-bitwise-not")]
    [InlineData("negate", "unary.remove-negate unary.plus-to-minus unary.remove-bitwise-not")]
    [InlineData("Update operators", "unary.postdec-to-postinc unary.postinc-to-postdec unary.predec-to-preinc unary.preinc-to-predec")]
    [InlineData("increment", "unary.postdec-to-postinc unary.postinc-to-postdec unary.predec-to-preinc unary.preinc-to-predec")]
    [InlineData("decrement", "unary.postdec-to-postinc unary.postinc-to-postdec unary.predec-to-preinc unary.preinc-to-predec")]
    [InlineData("Checked statements", "checked.*")]
    [InlineData("Linq methods", "linq.*")]
    [InlineData("Linq method", "linq.*")]
    [InlineData("Bitwise operators", "bit.*")]
    [InlineData("Object initializers", "")]
    [InlineData("Initializer", "initializer.*")]
    [InlineData("ArrayCreation", "initializer.array-to-empty")]
    [InlineData("Array creation expression", "initializer.array-to-empty")]
    [InlineData("Collection expressions", "initializer.collection-expression-to-empty initializer.empty-collection-expression-to-default")]
    [InlineData("CollectionExpression", "initializer.collection-expression-to-empty initializer.empty-collection-expression-to-default")]
    [InlineData("Regex mutators", "regex.*")]
    [InlineData("Regex mutation", "regex.*")]
    [InlineData("Regex mutations", "regex.*")]
    [InlineData("Null coalescing expression", "null.* assign.coalesce-to-plain")]
    [InlineData("Conditional operator mutator", "conditional.*")]
    [InlineData("NegateConditional", "conditional.negate")]
    [InlineData("Math", "math.*")]
    [InlineData("methods", "")]
    [InlineData("Something else", "")]
    [InlineData("Equality", "eq.* rel.* pattern.negate pattern.remove-not pattern.lt-to-le pattern.lt-to-ge pattern.le-to-lt pattern.le-to-gt pattern.gt-to-ge pattern.gt-to-le pattern.ge-to-gt pattern.ge-to-lt")]
    [InlineData("String literals", "string.to-empty string.empty-to-filled string.empty-field-to-filled string.interpolated-to-empty string.isnullor-to-null-check string.isnullorempty-to-empty-check string.isnullorwhitespace-to-isnullorempty string.isnullorwhitespace-to-blank-check")]
    [InlineData("string literal", "string.to-empty string.empty-to-filled string.empty-field-to-filled string.interpolated-to-empty string.isnullor-to-null-check string.isnullorempty-to-empty-check string.isnullorwhitespace-to-isnullorempty string.isnullorwhitespace-to-blank-check")]
    public void Every_stryker_mutator_has_its_counterparts(string stryker, string patterns) =>
        Assert.Equal(patterns, string.Join(' ', StrykerMutators.Map(stryker)));

    [Fact]
    public void Every_pattern_a_name_maps_to_is_a_mutator_of_the_engine()
    {
        string[] ids = [.. MutationEngine.Mutators.Select(m => m.Id)];
        foreach (string name in (string[])["Statement", "Arithmetic", "Block", "Equality", "Boolean", "Logical", "Assignment", "Unary", "Update", "Checked", "Linq", "String", "StringMethod", "Bitwise", "Initializer", "ArrayCreation", "CollectionExpression", "Regex", "NullCoalescing", "Math", "Conditional", "NegateConditional"])
        {
            IReadOnlyList<string> patterns = StrykerMutators.Map(name);
            Assert.NotEmpty(patterns);
            Assert.All(patterns, p => Assert.Contains(ids, id => p.EndsWith(".*", StringComparison.Ordinal) ? id.StartsWith(p[..^1], StringComparison.Ordinal) : id == p));
        }
    }

    [Fact]
    public void A_linq_method_maps_to_its_own_mutators()
    {
        string[] first = [.. MutationEngine.Mutators.Select(m => m.Id).Where(id => id.StartsWith("linq.first-to-", StringComparison.Ordinal))];
        Assert.NotEmpty(first);
        Assert.Equal(first, StrykerMutators.Map("Linq. First "));
        Assert.Equal(["linq.remove-distinct"], StrykerMutators.Map("linq.Distinct"));
        Assert.Empty(StrykerMutators.Map("linq.Nothing"));
        Assert.Empty(StrykerMutators.Map("string.First"));
        Assert.Empty(StrykerMutators.Map(".First"));
    }

    [Fact]
    public void String_methods_are_every_string_mutator_that_is_no_literal()
    {
        string[] literals = [.. StrykerMutators.Map("String")];
        string[] methods = [.. MutationEngine.Mutators.Select(m => m.Id).Where(id => id.StartsWith("string.", StringComparison.Ordinal)).Except(literals)];

        Assert.NotEmpty(methods);
        foreach (string name in (string[])["StringMethod", "String method", "String Methods", "String methods mutator"])
        {
            Assert.Equal(name == "String methods mutator" ? literals : methods, StrykerMutators.Map(name));
        }
    }

    [Fact]
    public void Ignored_mutations_become_excluded_mutators_once()
    {
        (MutateConfig config, string[] notes) = Import("\"ignore-mutations\": [\"Math\", \"math\", \"Nope\", \"Conditional\", \"NegateConditional\"]");

        Assert.Equal(["math.*", "conditional.*", "conditional.negate"], config.ExcludeMutators);
        Assert.Equal(["ignore-mutations: Nope has no mutate.net counterpart and was dropped."], notes);
    }

    [Fact]
    public void Mutation_levels_keep_their_name()
    {
        Assert.Equal("Advanced", Import("\"mutation-level\": \"advanced\"").Config.MutationLevel);

        (MutateConfig config, string[] notes) = Import("\"mutation-level\": \"High\"");
        Assert.Null(config.MutationLevel);
        Assert.Equal(["mutation-level: 'High' is not Basic, Standard, Advanced or Complete and was dropped."], notes);
    }

    [Theory]
    [InlineData("\"HTML\", \"Markdown\", \"html\"", "html markdown")]
    [InlineData("\"json\", \"json\"", "json stryker")]
    [InlineData("\"html\", \"all\", \"progress\"", "json html markdown stryker")]
    [InlineData("\"dots\", \"cleartext\", \"cleartexttree\", \"Progress\"", "")]
    public void Reporters_keep_what_mutate_net_writes(string reporters, string kept)
    {
        (MutateConfig config, string[] notes) = Import($"\"reporters\": [{reporters}]");

        Assert.Equal(kept, string.Join(' ', config.Reporters));
        Assert.Empty(notes);
    }

    [Fact]
    public void Other_reporters_are_dropped_with_one_note()
    {
        (MutateConfig config, string[] notes) = Import("\"reporters\": [\"Dashboard\", \"html\", \"Statsd\"]");

        Assert.Equal(["html"], config.Reporters);
        Assert.Equal(["reporters: Dashboard, Statsd not carried over (mutate.net writes json, html, markdown, stryker, toon, pdf and github, and its dashboard reporter uploads to its own dashboard, see docs/dashboard.md)."], notes);
    }

    [Theory]
    [InlineData("4", "1500", 4, 1500)]
    [InlineData("\"4\"", "\"1500\"", 4, 1500)]
    [InlineData("\"four\"", "1.5", null, null)]
    [InlineData("true", "null", null, null)]
    public void Numbers_may_be_strings(string concurrency, string timeout, int? expectedConcurrency, int? expectedTimeout)
    {
        MutateConfig config = Import($"\"concurrency\": {concurrency}, \"additional-timeout\": {timeout}").Config;

        Assert.Equal((expectedConcurrency, expectedTimeout), (config.Concurrency, config.TimeoutMs));
    }

    [Fact]
    public void Build_settings_become_msbuild_properties()
    {
        (MutateConfig config, string[] notes) = Import("\"configuration\": \"Release\", \"target-framework\": \"net10.0\"");
        Assert.Equal([("Configuration", "Release"), ("TargetFramework", "net10.0")], config.MSBuildProperties.Select(p => (p.Key, p.Value)));
        Assert.Empty(notes);

        Assert.Empty(Import("\"configuration\": \"\", \"target-framework\": 10").Config.MSBuildProperties);
    }

    [Fact]
    public void Thresholds_may_be_strings_and_break_at_wins()
    {
        ThresholdsConfig thresholds = Import("\"thresholds\": { \"high\": \"90.5\", \"low\": 70, \"break\": \"x\" }").Config.Thresholds!;
        Assert.Equal((90.5, 70, null), (thresholds.High, thresholds.Low, thresholds.Break));

        thresholds = Import("\"thresholds\": { \"high\": 90, \"break\": 10 }, \"break-at\": 20").Config.Thresholds!;
        Assert.Equal((90, null, 20), (thresholds.High, thresholds.Low, thresholds.Break));

        thresholds = Import("\"break-at\": 20").Config.Thresholds!;
        Assert.Equal((null, null, 20), (thresholds.High, thresholds.Low, thresholds.Break));
        Assert.Null(Import("\"thresholds\": 5").Config.Thresholds);
    }

    [Theory]
    [InlineData("true", "master")]
    [InlineData("false", null)]
    [InlineData("\"main\"", null)]
    [InlineData("{ }", "master")]
    [InlineData("{ \"target\": \"main\" }", "main")]
    [InlineData("{ \"enabled\": true, \"target\": \"main\" }", "main")]
    [InlineData("{ \"enabled\": false, \"target\": \"main\" }", null)]
    [InlineData("{ \"target\": \"main\", \"ignore-changes-in\": [] }", "main")]
    public void Since_keeps_its_target(string since, string? target)
    {
        (MutateConfig config, string[] notes) = Import($"\"since\": {since}");

        Assert.Equal(target, config.Since);
        Assert.Empty(notes);
    }

    [Fact]
    public void Since_drops_ignored_changes() =>
        Assert.Equal(["since.ignore-changes-in is not supported and was dropped."], Import("\"since\": { \"ignore-changes-in\": \"a.md\" }").Notes);

    [Theory]
    [InlineData("true", true)]
    [InlineData("{ }", true)]
    [InlineData("{ \"enabled\": true }", true)]
    [InlineData("{ \"enabled\": false }", null)]
    [InlineData("false", null)]
    [InlineData("\"yes\"", null)]
    public void A_baseline_becomes_the_incremental_file(string baseline, bool? incremental)
    {
        (MutateConfig config, string[] notes) = Import($"\"baseline\": {baseline}");

        Assert.Equal(incremental, config.Incremental);
        Assert.Equal(incremental is null ? [] : ["baseline: mapped to incremental (one mutate-incremental.json; keep it per branch with a CI cache or commit it). Its provider settings were dropped."], notes);
    }

    [Fact]
    public void A_test_filter_that_cannot_be_read_is_kept_with_a_note()
    {
        Assert.Equal(("Name=A", 0), (Import("\"test-case-filter\": \"Name=A\"").Config.TestFilter, Import("\"test-case-filter\": \"Name=A\"").Notes.Length));

        (MutateConfig config, string[] notes) = Import("\"test-case-filter\": \"(\"");
        Assert.Equal("(", config.TestFilter);
        Assert.False(MutateNet.Core.TestFilter.TryParse("(", out _, out string? reason));
        Assert.Equal([$"test-case-filter: {reason} Fix testFilter in mutate.json."], notes);
    }

    [Theory]
    [InlineData("coverage-analysis", "mutate.net always records per-test coverage. Dropped.")]
    [InlineData("disable-bail", "mutate.net stops at the first failing test. Dropped.")]
    [InlineData("disable-mix-mutants", "mutate.net always tests one mutant per run. Dropped.")]
    [InlineData("dashboard-url", "the Stryker dashboard is not supported; mutate.net has its own (dashboard.baseUrl, see docs/dashboard.md). Dropped.")]
    [InlineData("project-info", "the Stryker dashboard is not supported; set dashboard.project and dashboard.version for mutate.net's own. Dropped.")]
    [InlineData("language-version", "the project's own LangVersion is used. Dropped.")]
    [InlineData("msbuild-path", "the dotnet SDK's MSBuild is used. Dropped.")]
    [InlineData("verbosity", "Dropped.")]
    [InlineData("log-to-file", "Dropped.")]
    [InlineData("break-on-initial-test-failure", "mutate.net always stops when the tests fail before mutation. Dropped.")]
    [InlineData("solution", "not needed to mutate one project; to mutate every project of a solution, set \"solution\" in mutate.json or pass --solution. Dropped.")]
    public void Settings_without_a_counterpart_are_dropped_with_a_note(string setting, string note) =>
        Assert.Equal([$"{setting}: {note}"], Import($"\"{setting}\": 1").Notes);

    [Fact]
    public void Mutate_globs_keep_their_form_but_for_character_spans_and_rooted_paths()
    {
        _box.Write("src/Shop.csproj", "<Project />");
        string rooted = _box.PathOf("src", "Orders", "*.cs").Replace('\\', '/');
        string outside = _box.PathOf("other", "*.cs").Replace('\\', '/');
        string Settings(string more) => $"\"mutate\": [\"a.cs{{1..2}}\", \"{{a..b}}\", \"a{{b,c}}\", \"x..{{y\", \"!b.cs\", \"{rooted}\", \"!{rooted}\", \"{outside}\", \"!{outside}\"]{more}";

        (MutateConfig config, string[] notes) = Import(Settings(", \"project\": \"Shop\""));
        Assert.Equal(["a.cs", "{a..b}", "a{b,c}", "x..{y", "!b.cs", "Orders/*.cs", "!Orders/*.cs", outside, "!" + outside], config.Mutate);
        Assert.Equal(["mutate: a.cs{1..2} counts characters, which only become lines when the pattern is the path of one file from the project. It became a.cs (the whole file); write the lines yourself, such as a.cs:10-40."], notes);

        // Without a project there is nothing to be relative to.
        File.Delete(_box.PathOf("src", "Shop.csproj"));
        Assert.Equal([rooted, "!" + rooted], Import(Settings("")).Config.Mutate[5..7]);
    }

    [Fact]
    public void Character_spans_of_a_file_become_its_lines()
    {
        _box.Write("src/Shop.csproj", "<Project />");
        _box.Write("src/Orders/Order.cs", "one\ntwo\nthree\nfour\n");

        (MutateConfig config, string[] notes) = Import("\"project\": \"Shop\", \"mutate\": [\"Orders/Order.cs{0..5}{9..999}\", \"!Orders/Order.cs{4..5}\", \"!**/*.cs{1..2}\"]");

        Assert.Multiple(
            () => config.Mutate.ShouldBe(["Orders/Order.cs:1-2", "Orders/Order.cs:3-5", "!Orders/Order.cs:2-2"]),
            () => notes.ShouldBe(
            [
                "mutate: Orders/Order.cs{0..5}{9..999} counts characters; it became the lines Orders/Order.cs:1-2, Orders/Order.cs:3-5.",
                "mutate: !Orders/Order.cs{4..5} counts characters; it became the lines !Orders/Order.cs:2-2.",
                "mutate: !**/*.cs{1..2} counts characters, which only become lines when the pattern is the path of one file from the project. Dropped; write the lines yourself, such as !**/*.cs:10-40.",
            ]));
    }

    [Fact]
    public void Ignored_methods_are_kept()
    {
        (MutateConfig config, string[] notes) = Import("\"ignore-methods\": [\"*Log*\", \"ArgumentException.ctor\"]");

        Assert.Multiple(() => config.IgnoreMethods.ShouldBe(["*Log*", "ArgumentException.ctor"]), () => notes.ShouldBeEmpty());
    }

    [Fact]
    public void Test_projects_are_files_or_folders_with_one()
    {
        TestProject("tests/One/One.csproj");
        TestProject("tests/Two/Two.fsproj");
        TestProject("tests/Many/A.csproj");
        TestProject("tests/Many/B.csproj");

        (MutateConfig config, string[] notes) = Import("\"test-projects\": [\"tests\\\\One\\\\One.csproj\", \"tests/One\", \"tests/Two\", \"tests/Many\", \"gone\", \"\"]");
        Assert.Equal(["tests/One/One.csproj", "tests/Two/Two.fsproj"], config.TestProjects);
        Assert.Equal(
            [
                "test-projects: tests/Many was not found from ~, where Stryker resolves it; check the path in mutate.json.",
                "test-projects: gone was not found from ~, where Stryker resolves it; check the path in mutate.json.",
            ],
            notes);

        Assert.Equal(["tests/One/One.csproj"], Import("\"test-project\": \"tests/One\"").Config.TestProjects);
        Assert.Equal(["tests/Two/Two.fsproj"], Import("\"test-project\": \"tests/One\", \"test-projects\": \"tests/Two\"").Config.TestProjects);
        Assert.Empty(Import("\"test-project\": 1").Config.TestProjects);
    }

    [Fact]
    public void A_project_in_the_folder_is_the_one_to_mutate_or_the_tests()
    {
        _box.Write("Shop.csproj", "<Project />");
        TestProject("tests/Shop.Tests.csproj", "Shop.csproj", "lib/Lib.csproj");
        Assert.Equal(("Shop.csproj", 0), (Import("").Config.Project, Import("").Config.TestProjects.Count));
        Assert.Equal("Shop.csproj", Import("\"test-projects\": [\"tests\"]").Config.Project);

        // The folder's project may be the test project, listed or not.
        File.Delete(_box.PathOf("Shop.csproj"));
        TestProject("Shop.Tests.csproj", "src/Shop.csproj");
        foreach (string settings in (string[])["", "\"test-projects\": [\"Shop.Tests.csproj\"]"])
        {
            MutateConfig config = Import(settings).Config;
            Assert.Equal("src/Shop.csproj", config.Project);
            Assert.Equal(["Shop.Tests.csproj"], config.TestProjects);
        }
    }

    [Fact]
    public void Several_referenced_projects_leave_the_choice_open()
    {
        TestProject("Shop.Tests.csproj", "src/Shop.csproj", "src/Bills.csproj");

        (MutateConfig config, string[] notes) = Import("");

        Assert.Null(config.Project);
        Assert.Equal(["project: the test projects reference 2 projects; set \"project\" in mutate.json to the one to mutate."], notes);
    }

    [Fact]
    public void A_named_project_is_looked_up_among_the_references_first()
    {
        TestProject("tests/Shop.Tests.csproj", "src/Shop.csproj", "src/Shop.Orders.csproj", "src/Bills.csproj");
        _box.Write("other/Bills.csproj", "<Project />");
        _box.Write("other/Else.fsproj", "<Project />");
        const string Tests = "\"test-project\": \"tests/Shop.Tests.csproj\", ";

        Assert.Equal("src/Bills.csproj", Import(Tests + "\"project\": \"bills\"").Config.Project);
        Assert.Equal("src/Bills.csproj", Import(Tests + "\"project-file\": \"Bills.csproj\"").Config.Project);
        Assert.Equal("src/Shop.csproj", Import(Tests + "\"project\": \"shop\"").Config.Project);
        Assert.Equal("src/Shop.csproj", Import(Tests + "\"project\": \"SHOP.csproj\"").Config.Project);
        Assert.Equal("src/Shop.csproj", Import(Tests + "\"project\": \"src\\\\shop.csproj\"").Config.Project);
        // Not among them: a path from here, then anywhere under here.
        Assert.Equal("other/Bills.csproj", Import(Tests + "\"project\": \"other/Bills.csproj\"").Config.Project);
        Assert.Equal("other/Else.fsproj", Import(Tests + "\"project\": \"Else\"").Config.Project);

        (MutateConfig config, string[] notes) = Import(Tests + "\"project\": \"src\"");
        Assert.Null(config.Project);
        Assert.Equal(["project: src matches 3 projects (src/Shop.csproj, src/Shop.Orders.csproj, src/Bills.csproj); set \"project\" in mutate.json to the one to mutate."], notes);

        (config, notes) = Import(Tests + "\"project\": \"Gone\"");
        Assert.Null(config.Project);
        Assert.Equal(["project: Gone is not referenced by the test projects and was not found from ~; set \"project\" in mutate.json."], notes);
    }

    [Fact]
    public void The_project_named_exactly_wins_over_one_whose_name_ends_the_same()
    {
        _box.Write("src/MyShop/MyShop.csproj", "<Project />");
        _box.Write("src/Shop/Shop.csproj", "<Project />");

        Assert.Equal("src/Shop/Shop.csproj", Import("\"project\": \"Shop.csproj\"").Config.Project);
        // Part of a path, with either slash.
        Assert.Equal("src/MyShop/MyShop.csproj", Import("\"project\": \"src\\\\My\"").Config.Project);
        Assert.Equal("src/MyShop/MyShop.csproj", Import("\"project\": \"src/My\"").Config.Project);
    }

    [Fact]
    public void A_project_in_a_hidden_folder_is_found()
    {
        string project = _box.Write(".tools/Shop/Shop.csproj", "<Project />");
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(project, FileAttributes.Hidden); // elsewhere the dot hides the folder
        }

        Assert.Equal(".tools/Shop/Shop.csproj", Import("\"project\": \"Shop\"").Config.Project);
    }

    [Fact]
    public void Looks_for_a_project_five_folders_deep_and_not_in_build_output()
    {
        foreach (string folder in (string[])["bin", "obj", "node_modules", ".git", ".vs", ".mutate", "StrykerOutput", "OBJ"])
        {
            _box.Write($"{folder}/Shop.csproj", "<Project />");
        }

        _box.Write("1/2/3/4/5/6/Shop.csproj", "<Project />");
        Assert.Null(Import("\"project\": \"Shop\"").Config.Project);

        _box.Write("1/2/3/4/5/Shop.csproj", "<Project />");
        Assert.Equal("1/2/3/4/5/Shop.csproj", Import("\"project\": \"Shop\"").Config.Project);
    }

    [Theory]
    [InlineData("All.slnx", "<Solution><Project Path=\"apps/Shop/Shop.csproj\" /><Project Path=\"apps/Gone.csproj\" /><Project Path=\"apps/readme.md\" /></Solution>")]
    [InlineData("All.sln", "Project(\"{F}\") = \"Shop\", \"apps\\Shop\\Shop.csproj\", \"{1}\"\nEndProject\nProject(\"{F}\") = \"Gone\", \"apps\\Gone.csproj\", \"{2}\"\n")]
    public void The_solutions_projects_come_before_other_folders(string name, string text)
    {
        _box.Write(name, text);
        _box.Write("apps/Shop/Shop.csproj", "<Project />");
        _box.Write("apps/readme.md");
        _box.Write("old/Shop/Shop.csproj", "<Project />");

        // By default the folder's only solution; or the one named.
        Assert.Equal("apps/Shop/Shop.csproj", Import("\"project\": \"Shop\"").Config.Project);
        (MutateConfig config, string[] notes) = Import($"\"project\": \"Shop\", \"solution\": \"{name}\"");
        Assert.Equal("apps/Shop/Shop.csproj", config.Project);
        Assert.Equal(["solution: not needed to mutate one project; to mutate every project of a solution, set \"solution\" in mutate.json or pass --solution. Dropped."], notes);
        Assert.Contains("project: readme is not referenced by the test projects and was not found from ~; set \"project\" in mutate.json.", Import("\"project\": \"readme\"").Notes);

        // Two solutions: neither is meant.
        _box.Write("More.slnx", "<Solution />");
        Assert.Matches(@"^project: Shop matches 2 projects \((apps|old)/Shop/Shop\.csproj, (apps|old)/Shop/Shop\.csproj\); set ", Assert.Single(Import("\"project\": \"Shop\"").Notes));
    }

    [Fact]
    public void Solution_mode_is_noted_when_the_solution_is_here_and_no_test_project_is_named()
    {
        _box.Write("All.slnx", "<Solution />");
        Assert.Equal(["solution: Stryker mutates every project of All.slnx from here; set \"project\" in mutate.json to mutate one of them, or \"solution\" to mutate every C# and F# project."], Import("").Notes);

        TestProject("tests/A.Tests.csproj");
        Assert.Empty(Import("\"test-projects\": [\"tests\"]").Notes);

        File.Delete(_box.PathOf("All.slnx"));
        _box.Write("build/All.slnx", "<Solution />");
        Assert.DoesNotContain(Import("\"solution\": \"build/All.slnx\"").Notes, n => n.Contains("Stryker mutates every project", StringComparison.Ordinal));
        Assert.Equal("solution: Gone.sln was not found from ~, where Stryker resolves it. Dropped.", Import("\"solution\": \"Gone.sln\"").Notes[0]);
    }

    [Fact]
    public async Task Import_reads_comments_and_checks_the_base_path()
    {
        string file = _box.Write("stryker.JSON", "{ // a comment\n \"stryker-config\": { \"concurrency\": 2, }, }");
        CancellationToken token = TestContext.Current.CancellationToken;

        Assert.Equal(2, (await StrykerConfig.ImportAsync(file, token)).Config.Concurrency);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => StrykerConfig.ImportAsync(file, token, basePath: _box.PathOf("gone")));
        Assert.Equal("The base path ~/gone does not exist.", _box.Plain(error.Message));
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => StrykerConfig.ImportAsync(_box.PathOf("a.yaml"), token));
        Assert.Equal("Only the JSON form of the Stryker config can be read. Convert the YAML file to stryker-config.json first.", error.Message);
    }

    [Theory]
    [InlineData("Stryker.yaml", null, true)]
    [InlineData("orders.json", "{ /* */ \"stryker-config\": {}, }", true)]
    [InlineData("mutate.json", "{ \"project\": \"a\" }", false)]
    [InlineData("list.json", "[]", false)]
    [InlineData("broken.json", "{", false)]
    public async Task A_stryker_config_is_known_by_its_name_or_its_content(string name, string? text, bool expected)
    {
        string path = text is null ? _box.PathOf(name) : _box.Write(name, text);

        Assert.Equal(expected, await StrykerConfig.IsStrykerConfigAsync(path, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Stryker-Config.json", "mutate.json")]
    [InlineData("stryker_config.a.json", "mutate.a.json")]
    [InlineData("strykerconfig-a.json", "mutate.a.json")]
    [InlineData("stryker_a.json", "mutate.a.json")]
    [InlineData("stryker a.json", "mutate.a.json")]
    [InlineData("stryker.stryker.json", "mutate.stryker.json")]
    [InlineData("strykerconfigstryker.json", "mutate.stryker.json")]
    [InlineData("_a-b_.json", "mutate.a-b.json")]
    public void The_target_is_named_after_what_the_config_covers(string source, string target) => Assert.Equal(target, StrykerConfig.TargetFileName(source));

    [Fact]
    public void Several_spans_leave_the_file() =>
        Assert.Equal(["a.cs"], Import("\"mutate\": \"a.cs{1..2}{5..7}\"").Config.Mutate);

    [Fact]
    public void A_solution_that_is_not_found_is_not_read()
    {
        _box.Write("src/Shop.csproj", "<Project />");

        (MutateConfig config, string[] notes) = Import("\"solution\": \"Gone.slnx\"");
        Assert.Null(config.Project);
        Assert.Equal("solution: Gone.slnx was not found from ~, where Stryker resolves it. Dropped.", notes[0]);
        Assert.DoesNotContain(notes, n => n.Contains("Stryker mutates every project", StringComparison.Ordinal));

        Assert.Equal("src/Shop.csproj", Import("\"solution\": \"Gone.slnx\", \"project\": \"Shop\"").Config.Project);
    }

    [Fact]
    public void Project_comes_before_project_file()
    {
        _box.Write("one/A.csproj", "<Project />");
        _box.Write("two/B.csproj", "<Project />");

        Assert.Equal("one/A.csproj", Import("\"project\": \"A\", \"project-file\": \"B\"").Config.Project);
    }

    [Theory]
    [InlineData("linq..first")]
    [InlineData(".first")]
    public void A_name_with_a_dot_too_many_maps_to_nothing(string name) => Assert.Empty(StrykerMutators.Map(name));

    [Fact]
    public void A_list_that_is_none_is_empty() => Assert.Empty(Import("\"mutate\": 5").Config.Mutate);

    [Fact]
    public void A_name_may_start_above_the_folder_and_whole_folder_names_decide()
    {
        _box.Write("src/Shop/Shop.csproj", "<Project />");
        _box.Write("mysrc/Shop/Shop.csproj", "<Project />");
        string folder = Path.GetFileName(_box.Root);

        Assert.Equal("src/Shop/Shop.csproj", Import("\"project\": \"src/Shop/Shop.csproj\"").Config.Project);
        Assert.Equal("src/Shop/Shop.csproj", Import("\"project\": \"src\\\\Shop\\\\Shop.csproj\"").Config.Project);
        Assert.Equal("src/Shop/Shop.csproj", Import($"\"project\": \"{folder}/src/Shop/Shop.csproj\"").Config.Project);
        Assert.Null(Import($"\"project\": \"{folder}/Shop/Shop.csproj\"").Config.Project);
    }

    [Fact]
    public async Task A_project_outside_the_folder_is_found_by_its_path()
    {
        _box.Write("lib/Lib.csproj", "<Project />");
        _box.Write("app/stryker-config.json", """{ "stryker-config": { "project": "../lib/Lib.csproj" } }""");

        Assert.Equal("../lib/Lib.csproj", (await StrykerConfig.ImportAsync(_box.PathOf("app", "stryker-config.json"), TestContext.Current.CancellationToken)).Config.Project);
    }

    [Fact]
    public void A_folder_that_may_not_be_opened_is_passed_over()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Only for a user whom permissions stop, where files have a mode.");
        if (OperatingSystem.IsWindows())
        {
            return; // for the compiler: skipped above
        }

        string locked = _box.PathOf("a");
        Directory.CreateDirectory(locked);
        _box.Write("b/Shop.csproj", "<Project />");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Assert.Equal("b/Shop.csproj", Import("\"project\": \"Shop\"").Config.Project);
            Assert.Empty(CliApp.RazorExtensions(_box.PathOf("b", "Shop.csproj")));
            Assert.Empty(CliApp.RazorExtensions(_box.PathOf("Shop.csproj")));
            _box.Write("b/Cart.razor", "<p />");
            Assert.Equal([".razor"], CliApp.RazorExtensions(_box.PathOf("b", "Shop.csproj")));
            _box.Write("b/Pages/Index.cshtml", "<p />");
            Assert.Equal([".razor", ".cshtml"], CliApp.RazorExtensions(_box.PathOf("b", "Shop.csproj")));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
