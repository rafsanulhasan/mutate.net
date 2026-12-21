using System.Text.Json;
using MutateNet.Cli;

namespace MutateNet.CSharp.Tests;

public sealed class StrykerConfigTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-stryker-" + Guid.NewGuid().ToString("N"));

    public StrykerConfigTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "Shop"));
        Directory.CreateDirectory(Path.Combine(_root, "tests", "Shop.Tests"));
        File.WriteAllText(Path.Combine(_root, "src", "Shop", "Shop.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
        File.WriteAllText(Path.Combine(_root, "tests", "Shop.Tests", "Shop.Tests.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="xunit.v3" />
                <ProjectReference Include="..\..\src\Shop\Shop.csproj" />
              </ItemGroup>
            </Project>
            """);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string TestsFolder => Path.Combine(_root, "tests", "Shop.Tests");

    private StrykerConfig.ImportResult Import(string json, string? target = null)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return StrykerConfig.Import(document.RootElement, TestsFolder, target);
    }

    [Fact]
    public void Finds_the_project_by_name_among_the_test_projects_references()
    {
        StrykerConfig.ImportResult result = Import("""{ "stryker-config": { "project": "Shop.csproj" } }""");

        Assert.Equal("../../src/Shop/Shop.csproj", result.Config.Project);
        Assert.Equal(["Shop.Tests.csproj"], result.Config.TestProjects);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public void Takes_the_only_referenced_project_when_none_is_named()
    {
        StrykerConfig.ImportResult result = Import("""{ "stryker-config": { } }""");

        Assert.Equal("../../src/Shop/Shop.csproj", result.Config.Project);
    }

    [Fact]
    public void Rewrites_paths_for_another_target_folder()
    {
        StrykerConfig.ImportResult result = Import("""{ "stryker-config": { "project": "Shop.csproj" } }""", _root);

        Assert.Equal("src/Shop/Shop.csproj", result.Config.Project);
        Assert.Equal(["tests/Shop.Tests/Shop.Tests.csproj"], result.Config.TestProjects);
    }

    [Fact]
    public void Converts_settings_and_notes_what_is_dropped()
    {
        StrykerConfig.ImportResult result = Import("""
            {
              // comments and trailing commas are fine
              "stryker-config": {
                "test-projects": ["Shop.Tests.csproj"],
                "mutate": ["**/*.cs", "!**/Migrations/*.cs", "Cart.cs{10..20}"],
                "ignore-mutations": ["Arithmetic operators", "linq.FirstOrDefault", "update", "Regex", "Teleport"],
                "reporters": ["html", "progress", "dashboard"],
                "concurrency": 3,
                "additional-timeout": 2500,
                "configuration": "Release",
                "target-framework": "net10.0",
                "since": { "enabled": true, "target": "main" },
                "thresholds": { "high": 80 },
              }
            }
            """);
        MutateConfig config = result.Config;

        Assert.Equal(["Shop.Tests.csproj"], config.TestProjects);
        Assert.Equal(["**/*.cs", "!**/Migrations/*.cs", "Cart.cs"], config.Mutate);
        Assert.Contains("arith.*", config.ExcludeMutators);
        Assert.Contains("linq.firstordefault-to-first", config.ExcludeMutators);
        Assert.Contains("unary.postinc-to-postdec", config.ExcludeMutators);
        Assert.Equal(["html"], config.Reporters);
        Assert.Equal(3, config.Concurrency);
        Assert.Equal(2500, config.TimeoutMs);
        Assert.Equal("Release", config.MSBuildProperties["Configuration"]);
        Assert.Equal("net10.0", config.MSBuildProperties["TargetFramework"]);
        Assert.Equal("main", config.Since);
        Assert.Contains(result.Notes, n => n.StartsWith("mutate:", StringComparison.Ordinal));
        Assert.Contains("regex.*", config.ExcludeMutators);
        Assert.Contains(result.Notes, n => n.Contains("Teleport", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("dashboard", StringComparison.Ordinal));
        Assert.Equal(80, config.Thresholds?.High);
        Assert.DoesNotContain(result.Notes, n => n.StartsWith("thresholds:", StringComparison.Ordinal));
    }

    [Fact]
    public void Maps_test_case_filter_to_test_filter()
    {
        StrykerConfig.ImportResult result = Import("""{ "stryker-config": { "test-case-filter": "Category!=Integration&FullyQualifiedName~Shop" } }""");
        StrykerConfig.ImportResult broken = Import("""{ "stryker-config": { "test-case-filter": "(Category=Slow" } }""");

        Assert.Equal("Category!=Integration&FullyQualifiedName~Shop", result.Config.TestFilter);
        Assert.DoesNotContain(result.Notes, n => n.Contains("test-case-filter", StringComparison.Ordinal));
        Assert.Equal("(Category=Slow", broken.Config.TestFilter);
        Assert.Contains(broken.Notes, n => n.StartsWith("test-case-filter:", StringComparison.Ordinal) && n.Contains("not closed", StringComparison.Ordinal));
    }

    [Fact]
    public void Maps_thresholds_and_break_at()
    {
        MutateConfig config = Import("""{ "stryker-config": { "thresholds": { "high": 90, "low": 70, "break": 50 } } }""").Config;
        MutateConfig breakAt = Import("""{ "stryker-config": { "break-at": 40 } }""").Config;

        Assert.Equal(90, config.Thresholds?.High);
        Assert.Equal(70, config.Thresholds?.Low);
        Assert.Equal(50, config.Thresholds?.Break);
        Assert.Null(breakAt.Thresholds?.High);
        Assert.Equal(40, breakAt.Thresholds?.Break);
    }

    [Fact]
    public void Stryker_json_reporter_also_writes_the_stryker_report()
    {
        Assert.Equal(["json", "stryker"], Import("""{ "stryker-config": { "reporters": ["json"] } }""").Config.Reporters);
        Assert.Equal(["json", "html", "markdown", "stryker"], Import("""{ "stryker-config": { "reporters": ["all"] } }""").Config.Reporters);
    }

    [Theory]
    [InlineData("String", "string.to-empty")]
    [InlineData("Boolean literals", "bool.*")]
    [InlineData("Equality operators", "rel.*")]
    [InlineData("Null coalescing", "null.*")]
    [InlineData("Math methods", "math.*")]
    public void Maps_stryker_mutator_names(string stryker, string expected)
    {
        Assert.Contains(expected, StrykerConfig.MapMutator(stryker));
    }

    [Fact]
    public void String_method_mutations_are_separate_from_string_literals()
    {
        IReadOnlyList<string> methods = StrykerConfig.MapMutator("StringMethod");

        Assert.Contains("string.startswith-to-endswith", methods);
        Assert.DoesNotContain("string.to-empty", methods);
    }

    [Theory]
    [InlineData("stryker-config.json", "mutate.json")]
    [InlineData("stryker-config.orders.json", "mutate.orders.json")]
    [InlineData("stryker-orders.json", "mutate.orders.json")]
    [InlineData("orders.json", "mutate.orders.json")]
    public void Names_the_target_after_the_source(string source, string target)
    {
        Assert.Equal(target, StrykerConfig.TargetFileName(source));
    }

    [Fact]
    public async Task Migrate_writes_one_file_per_focused_config_into_the_target_folder()
    {
        File.WriteAllText(Path.Combine(TestsFolder, "stryker-config.orders.json"), """{ "stryker-config": { "mutate": ["Orders/**/*.cs"] } }""");
        File.WriteAllText(Path.Combine(TestsFolder, "stryker-config.cart.json"), """{ "stryker-config": { "mutate": ["Cart/**/*.cs"] } }""");
        string target = Path.Combine(_root, "mutate");
        var output = new StringWriter();

        int exit = await CliApp.RunAsync(
            ["migrate", "--source", Path.Combine(TestsFolder, "stryker-config.*.json"), "--target", target],
            "dotnet mutate", output, new StringWriter(), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Success, exit);
        MutateConfig orders = await MutateConfig.ReadAsync(Path.Combine(target, "mutate.orders.json"), TestContext.Current.CancellationToken);
        Assert.Equal(["Orders/**/*.cs"], orders.Mutate);
        Assert.Equal("../src/Shop/Shop.csproj", orders.Project);
        Assert.Equal(["../tests/Shop.Tests/Shop.Tests.csproj"], orders.TestProjects);
        Assert.True(File.Exists(Path.Combine(target, "mutate.cart.json")));
    }

    private static async Task<StrykerConfig.ImportResult> ImportFileAsync(string configPath, string json, string workingDirectory)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        await File.WriteAllTextAsync(configPath, json, TestContext.Current.CancellationToken);

        // What 'dotnet mutate run' does with a Stryker config: its paths are read from the working directory, and the
        // result's paths are relative to it.
        return await StrykerConfig.ImportAsync(configPath, TestContext.Current.CancellationToken, workingDirectory, workingDirectory);
    }

    [Fact]
    public async Task Run_from_the_configs_own_folder_reads_its_paths_from_there()
    {
        StrykerConfig.ImportResult result = await ImportFileAsync(Path.Combine(TestsFolder, "stryker-config.json"), """
            { "stryker-config": { "project": "../../src/Shop/Shop.csproj", "test-projects": ["./Shop.Tests.csproj"], "mutate": ["Orders/**/*.cs"] } }
            """, TestsFolder);

        Assert.Equal("../../src/Shop/Shop.csproj", result.Config.Project);
        Assert.Equal(["Shop.Tests.csproj"], result.Config.TestProjects);
        Assert.Equal(["Orders/**/*.cs"], result.Config.Mutate);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public async Task Run_from_a_parent_folder_with_the_config_in_a_subfolder_reads_paths_from_the_working_directory()
    {
        // As with 'dotnet stryker -f build/stryker/stryker-config.json' run from the repository root: every path is
        // from the root, none from build/stryker.
        File.WriteAllText(Path.Combine(_root, "Shop.sln"), """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Shop", "src\Shop\Shop.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Shop.Tests", "tests\Shop.Tests\Shop.Tests.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            """);
        StrykerConfig.ImportResult result = await ImportFileAsync(Path.Combine(_root, "build", "stryker", "stryker-config.json"), """
            {
              "stryker-config": {
                "solution": "Shop.sln",
                "project": "src/Shop/Shop.csproj",
                "test-projects": ["tests/Shop.Tests/Shop.Tests.csproj", "tests\\Shop.Tests"],
                "mutate": ["**/*.cs", "!**/Migrations/*.cs"]
              }
            }
            """, _root);

        Assert.Equal("src/Shop/Shop.csproj", result.Config.Project);
        Assert.Equal(["tests/Shop.Tests/Shop.Tests.csproj"], result.Config.TestProjects);
        Assert.Equal(["**/*.cs", "!**/Migrations/*.cs"], result.Config.Mutate);
        Assert.DoesNotContain(result.Notes, n => n.Contains("not found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Paths_meant_for_the_working_directory_are_not_read_from_the_configs_folder()
    {
        // The same config run from its own folder: Stryker would not find these paths, and neither does mutate.net.
        StrykerConfig.ImportResult result = await ImportFileAsync(Path.Combine(_root, "build", "stryker", "stryker-config.json"), """
            { "stryker-config": { "test-projects": ["tests/Shop.Tests/Shop.Tests.csproj"] } }
            """, Path.Combine(_root, "build", "stryker"));

        Assert.Empty(result.Config.TestProjects);
        Assert.Contains(result.Notes, n => n.StartsWith("test-projects: tests/Shop.Tests/Shop.Tests.csproj was not found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_bare_project_name_is_searched_for_like_stryker_does()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "Billing"));
        File.WriteAllText(Path.Combine(_root, "src", "Billing", "Billing.csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
        File.WriteAllText(Path.Combine(_root, "src", "Shop", "Shop.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="..\Billing\Billing.csproj" /></ItemGroup></Project>
            """);

        // Referenced by the test project: found by name. Not referenced: found under the base path.
        StrykerConfig.ImportResult shop = await ImportFileAsync(Path.Combine(_root, "stryker-config.json"), """
            { "stryker-config": { "project": "Shop.csproj", "test-projects": ["tests/Shop.Tests"] } }
            """, _root);
        StrykerConfig.ImportResult billing = await ImportFileAsync(Path.Combine(_root, "stryker-config.json"), """
            { "stryker-config": { "project": "billing", "test-projects": ["tests/Shop.Tests"] } }
            """, _root);

        Assert.Equal("src/Shop/Shop.csproj", shop.Config.Project);
        Assert.Equal(["tests/Shop.Tests/Shop.Tests.csproj"], shop.Config.TestProjects);
        Assert.Equal("src/Billing/Billing.csproj", billing.Config.Project);
        Assert.Empty(billing.Notes);
    }

    [Fact]
    public async Task With_test_projects_and_no_project_the_project_in_the_working_directory_is_mutated()
    {
        StrykerConfig.ImportResult result = await ImportFileAsync(Path.Combine(_root, "src", "Shop", "stryker-config.json"), """
            { "stryker-config": { "test-projects": ["../../tests/Shop.Tests/Shop.Tests.csproj"] } }
            """, Path.Combine(_root, "src", "Shop"));

        Assert.Equal("Shop.csproj", result.Config.Project);
        Assert.Equal(["../../tests/Shop.Tests/Shop.Tests.csproj"], result.Config.TestProjects);
    }

    [Fact]
    public async Task Migrate_assumes_stryker_ran_in_the_configs_folder()
    {
        string config = Path.Combine(TestsFolder, "stryker-config.json");
        File.WriteAllText(config, """{ "stryker-config": { "project": "Shop.csproj", "test-projects": ["Shop.Tests.csproj"] } }""");
        var output = new StringWriter();

        int exit = await CliApp.RunAsync(["migrate", "--source", config], "dotnet mutate", output, new StringWriter(), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Success, exit);
        MutateConfig migrated = await MutateConfig.ReadAsync(Path.Combine(TestsFolder, "mutate.json"), TestContext.Current.CancellationToken);
        Assert.Equal("../../src/Shop/Shop.csproj", migrated.Project);
        Assert.Equal(["Shop.Tests.csproj"], migrated.TestProjects);
    }

    [Fact]
    public async Task Migrate_with_a_base_path_reads_the_paths_from_there_and_writes_them_for_the_target()
    {
        // Stryker ran from the repository root with -f build/stryker/stryker-config.json.
        string config = Path.Combine(_root, "build", "stryker", "stryker-config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, """{ "stryker-config": { "project": "src/Shop/Shop.csproj", "test-projects": ["tests/Shop.Tests/Shop.Tests.csproj"] } }""");
        var output = new StringWriter();
        var error = new StringWriter();

        int exit = await CliApp.RunAsync(["migrate", "--source", config, "--base-path", _root], "dotnet mutate", output, error, TestContext.Current.CancellationToken);
        int missing = await CliApp.RunAsync(["migrate", "--source", config, "--base-path", Path.Combine(_root, "nowhere"), "--force"], "dotnet mutate", new StringWriter(), new StringWriter(), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Success, exit);
        Assert.Equal(CliApp.UsageError, missing);
        MutateConfig migrated = await MutateConfig.ReadAsync(Path.Combine(_root, "build", "stryker", "mutate.json"), TestContext.Current.CancellationToken);
        Assert.Equal("../../src/Shop/Shop.csproj", migrated.Project);
        Assert.Equal(["../../tests/Shop.Tests/Shop.Tests.csproj"], migrated.TestProjects);
        Assert.DoesNotContain("note:", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_without_a_base_path_notes_paths_it_cannot_find_from_the_configs_folder()
    {
        string config = Path.Combine(_root, "build", "stryker", "stryker-config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, """{ "stryker-config": { "test-projects": ["tests/Shop.Tests/Shop.Tests.csproj"] } }""");
        var output = new StringWriter();

        int exit = await CliApp.RunAsync(["migrate", "--source", config], "dotnet mutate", output, new StringWriter(), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Success, exit);
        Assert.Contains("note: test-projects: tests/Shop.Tests/Shop.Tests.csproj was not found", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("--base-path", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Recognizes_a_stryker_config_by_its_content()
    {
        string path = Path.Combine(_root, "focus.json");
        File.WriteAllText(path, """{ "stryker-config": { } }""");
        string mutateJson = Path.Combine(_root, "mutate.json");
        File.WriteAllText(mutateJson, """{ "project": "x.csproj" }""");

        Assert.True(await StrykerConfig.IsStrykerConfigAsync(path, TestContext.Current.CancellationToken));
        Assert.False(await StrykerConfig.IsStrykerConfigAsync(mutateJson, TestContext.Current.CancellationToken));
    }
}
