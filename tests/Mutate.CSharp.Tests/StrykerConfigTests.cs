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
        Assert.Empty(result.Config.TestProjects);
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
