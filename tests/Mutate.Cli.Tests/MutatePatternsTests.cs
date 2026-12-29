using MutateNet.Core;
using static MutateNet.Cli.Tests.Fakes;

namespace MutateNet.Cli.Tests;

/// <summary><c>--mutate</c> patterns that match no file.</summary>
public sealed class MutatePatternsTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public MutatePatternsTests() => _cli.WriteShop();

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    [Theory]
    [InlineData()]
    [InlineData("--break-at", "100")]
    [InlineData("--no-test")]
    public async Task A_run_whose_patterns_match_nothing_stops_as_a_usage_error(params string[] more)
    {
        // Without mutants every threshold would be met.
        _cli.Module.Build = request => Result(request, "csharp");

        (int exit, _, string error) = await RunAsync(["--mutate", "Shopp.cs", "-m", "Tax/**", .. more]);

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.UsageError),
            () => error.ShouldBe("No file matches --mutate Shopp.cs, Tax/**. The patterns start from the project's folder; **/ in front of a name finds it in any folder below.\n"),
            () => File.Exists(_cli.PathOf(".mutate", "mutate-report.json")).ShouldBeFalse());
    }

    [Fact]
    public async Task A_pattern_that_matches_nothing_beside_others_is_a_warning()
    {
        (int exit, _, string error) = await RunAsync("--mutate", "Shop.cs", "--mutate", "Shopp.cs");

        (exit, error).ShouldBe((CliApp.Success, "warning: no file matches --mutate Shopp.cs.\n"));
    }

    [Theory]
    [InlineData("Shop.cs")]
    [InlineData("**/Shop.cs")]
    [InlineData("I*.cs")] // a file without mutants
    [InlineData("!Shop.cs")] // leaves out, asks for nothing
    public async Task Patterns_that_match_a_file_say_nothing(string pattern)
    {
        _cli.Write("src/Shop/IShop.cs", "interface IShop;");

        (int exit, _, string error) = await RunAsync("--mutate", pattern);

        (exit, error).ShouldBe((CliApp.Success, ""));
    }

    [Fact]
    public async Task The_patterns_of_several_projects_are_looked_at_together()
    {
        _cli.Write("src/Tax/Tax.csproj", "<Project />");
        _cli.Write("src/Tax/Rates.cs", "class Rates;");
        _cli.Module.Build = request => Result(request, "csharp");
        string[] both = ["--project", "src/Shop", "--project", "src/Tax", "--no-test", "--reporter", "json"];
        _cli.Host = _cli.Host with { BuildSolution = (_, _, _, _) => Task.FromResult((0, "")) };

        (int one, _, string oneError) = await _cli.RunAsync([.. both, "--mutate", "Rates.cs"]);
        (int none, _, string noneError) = await _cli.RunAsync([.. both, "--mutate", "Rate.cs"]);

        Assert.Multiple(
            () => (one, oneError).ShouldBe((CliApp.Success, "")),
            () => none.ShouldBe(CliApp.UsageError),
            () => noneError.ShouldStartWith("No file matches --mutate Rate.cs."));
    }

    [Fact]
    public void Folders_with_no_code_of_the_project_are_left_out()
    {
        foreach (string file in (string[])["bin/A.cs", "obj/A.cs", "node_modules/x/A.cs", ".git/A.cs", "A.fs"])
        {
            _cli.Write("lib/" + file);
        }

        var patterns = new MutatePatterns();
        patterns.Look(["**/A.*"], _cli.PathOf("lib"), "csharp", []);
        patterns.MatchNothing.ShouldBeTrue();

        patterns.Look(["**/A.*"], _cli.PathOf("lib"), "fsharp", []);
        Assert.Multiple(
            () => patterns.MatchNothing.ShouldBeFalse(),
            () => patterns.Unmatched.ShouldBeEmpty());
    }

    [Fact]
    public void Generated_files_and_those_outside_the_folder_count()
    {
        var patterns = new MutatePatterns();

        Should.NotThrow(() => patterns.Look(["../Shared/*.cs", "**/*.g.cs"], _cli.PathOf("nowhere"), "csharp", ["../Shared/Money.cs", "Gen/A.g.cs"]));

        (patterns.MatchNothing, patterns.Warning()).ShouldBe((false, null));
    }

    [Fact]
    public void Parts_are_put_together_and_a_pattern_for_a_whole_language_is_no_typo()
    {
        var all = new MutatePatterns();
        all.MatchNothing.ShouldBeFalse();
        var csharp = new MutatePatterns();
        csharp.Look(["A.cs", "B.cs", "**/*.razor"], _cli.Root, "csharp", ["A.cs"]);
        var go = new MutatePatterns();
        go.Look(["B.cs", "c.go"], _cli.Root, "go", []);

        all.Add(csharp);
        all.Add(go);

        Assert.Multiple(
            () => all.Unmatched.ShouldBe(["B.cs", "**/*.razor", "c.go"]),
            () => all.Warning().ShouldStartWith("warning: no file matches --mutate B.cs"));
    }
}
