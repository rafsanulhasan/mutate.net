namespace MutateNet.Cli.Tests;

/// <summary>Names of mutators and filters that do not exist.</summary>
public sealed class MutatorNamesTests : IDisposable
{
    private readonly CliSandbox _cli = new();

    public MutatorNamesTests() => _cli.WriteShop();

    public void Dispose() => _cli.Dispose();

    private Task<(int Exit, string Output, string Error)> RunAsync(params string[] args) =>
        _cli.RunAsync(["--project", "src/Shop/Shop.csproj", "--concurrency", "1", "--reporter", "json", .. args]);

    [Theory]
    [InlineData("--exclude-mutator", "arith.plus-to-mins", "--exclude-mutator: there is no mutator 'arith.plus-to-mins'. Did you mean 'arith.plus-to-minus'? Run 'list-mutators' to see them all.")]
    [InlineData("--exclude-mutator", "arit.*", "--exclude-mutator: there is no mutator 'arit.*'. Did you mean 'arith.*'? Run 'list-mutators' to see them all.")]
    [InlineData("--include-mutator", "raith.*", "--include-mutator: there is no mutator 'raith.*'. Did you mean 'arith.*'? Run 'list-mutators' to see them all.")]
    [InlineData("--exclude-mutator", "something-else", "--exclude-mutator: there is no mutator 'something-else'. Run 'list-mutators' to see them all.")]
    public async Task A_name_that_no_mutator_has_stops_the_run_with_the_nearest_one(string option, string name, string message)
    {
        (await RunAsync(option, name)).ShouldBe((CliApp.UsageError, "", message + "\n"));

        _cli.BuiltTests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_filter_that_is_not_there_stops_the_run_too()
    {
        (int exit, _, string error) = await RunAsync("--disable-equivalent-filter", "nothing");

        Assert.Multiple(
            () => exit.ShouldBe(CliApp.UsageError),
            () => error.ShouldBe("--disable-equivalent-filter: there is no filter 'nothing'. Run 'list-mutators' to see them, below the mutators.\n"));
    }

    [Theory]
    [InlineData("""{ "excludeMutators": ["arith.*", "logik.*"] }""", "\"excludeMutators\"")]
    [InlineData("""{ "includeMutators": ["logik.*"] }""", "\"includeMutators\"")]
    [InlineData("""{ "languages": { "csharp": { "excludeMutators": ["logik.*"] } } }""", "\"excludeMutators\"")]
    public async Task Names_in_the_settings_are_checked_as_well(string settings, string setting)
    {
        _cli.Write("mutate.json", settings);

        (int exit, _, string error) = await RunAsync();

        (exit, error).ShouldBe((CliApp.UsageError, $"{setting}: there is no mutator 'logik.*'. Did you mean 'logic.*'? Run 'list-mutators' to see them all.\n"));
    }

    [Theory]
    [InlineData("arith.plus-to-minus")]
    [InlineData("arith.*")]
    [InlineData("rx.*")]
    public async Task Names_there_are_say_nothing(string name)
    {
        (int exit, string output, string error) = await RunAsync("--exclude-mutator", name);

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => output.ShouldNotContain("another language"));
    }

    [Fact]
    public async Task A_name_of_another_language_is_only_a_note()
    {
        string python = MutatorNames.OfOtherLanguages(MutatorNames.All["python"], ["csharp"])[0];

        (int exit, string output, string error) = await RunAsync("--exclude-mutator", python);

        Assert.Multiple(
            () => (exit, error).ShouldBe((CliApp.Success, "")),
            () => output.ShouldContain($"note: {python}: a mutator of another language; it changes nothing here.\n"));
    }

    [Fact]
    public void Every_language_has_names()
    {
        string[] languages = ["csharp", "fsharp", "js", "rust", "go", "python", "java", "cpp", "php", "wasm", "native", "llvm"];

        Assert.Multiple(
            () => MutatorNames.All.Keys.Order().ShouldBe(languages.Order()),
            () => MutatorNames.All.Values.ShouldAllBe(ids => ids.Count > 5 && ids.Distinct().Count() == ids.Count),
            () => MutatorNames.OfOtherLanguages(["arith.plus-to-minus"], ["nothing"]).ShouldBe(["arith.plus-to-minus"]));
    }

    [Theory]
    [InlineData("store.redx.*", "store.redux.*")]
    [InlineData(" STORE.* ", "store.*")]
    [InlineData("store.redux.skpi", "store.redux.skip")]
    [InlineData("a", null)]
    [InlineData("quite.different", null)]
    public void The_nearest_name_can_be_a_group(string name, string? nearest) =>
        MutatorNames.Nearest(name, ["store.redux.skip", "store.fluxor.twice"]).ShouldBe(nearest);
}
