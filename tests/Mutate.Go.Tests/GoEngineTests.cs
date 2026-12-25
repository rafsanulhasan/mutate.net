using System.Runtime.InteropServices;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Go.Tests;

public sealed class GoEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-go-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = [];

    private static string CoreName => OperatingSystem.IsWindows() ? "mutate-go-core.exe" : "mutate-go-core";

    private static string GoName => OperatingSystem.IsWindows() ? "go.exe" : "go";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private GoEngine Locate(params string[] usualPlaces) =>
        GoEngine.Locate(_variables.GetValueOrDefault, Path.Combine(_root, "tool", "bin"), usualPlaces);

    [Fact]
    public void The_variable_names_the_engine_and_the_path_has_go()
    {
        string core = Touch("elsewhere", "core");
        string go = Touch("go path", GoName);
        _variables["MUTATE_GO_CORE"] = Path.Combine(_root, "go path", "..", "elsewhere", "core");
        _variables["PATH"] = string.Join(Path.PathSeparator, Path.Combine(_root, "empty"), $"\"{Path.Combine(_root, "go path")}\"");

        Assert.Equal(new GoEngine(core, go), Locate(Touch("usual", GoName)));
    }

    [Fact]
    public void A_variable_that_names_no_file_is_an_error()
    {
        Touch("tool", "go", "mutate-go-core", CoreName);
        string missing = Path.Combine(_root, "missing");
        _variables["MUTATE_GO_CORE"] = missing;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Locate(Touch("usual", GoName)));

        Assert.Equal($"MUTATE_GO_CORE points to {missing}, which does not exist.", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_the_variable_the_shipped_engine_comes_before_one_built_in_the_repository(string? configured)
    {
        _variables["MUTATE_GO_CORE"] = configured;
        string go = Touch("usual", GoName);
        string built = Touch("go", "mutate-go-core", CoreName);
        Assert.Equal(built, Locate(go).CorePath);

        string shipped = Touch("tool", "bin", "go", "native", RuntimeInformation.RuntimeIdentifier, CoreName);
        Assert.Equal(shipped, Locate(go).CorePath);
    }

    [Fact]
    public void A_missing_engine_says_how_to_get_it()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Locate(Touch("usual", GoName)));

        Assert.Equal("The Go engine (mutate-go-core) was not found. Build go/mutate-go-core, or set MUTATE_GO_CORE.", error.Message);
    }

    [Fact]
    public void Go_comes_from_the_path_then_goroot_then_the_usual_places()
    {
        _variables["MUTATE_GO_CORE"] = Touch("core");
        string first = Touch("usual 1", GoName);
        string second = Touch("usual 2", GoName);
        Assert.Equal(first, Locate(Path.Combine(_root, "nowhere"), first, second).GoPath);

        string inRoot = Touch("root", "bin", GoName);
        _variables["GOROOT"] = Path.Combine(_root, "root");
        Assert.Equal(inRoot, Locate(first).GoPath);

        string onPath = Touch("path", GoName);
        _variables["PATH"] = Path.Combine(_root, "path");
        Assert.Equal(onPath, Locate(first).GoPath);
    }

    [Fact]
    public void Missing_go_says_how_to_get_it()
    {
        _variables["MUTATE_GO_CORE"] = Touch("core");
        _variables["GOROOT"] = "";

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Locate());

        Assert.Equal("go was not found. Install Go from https://go.dev/dl, or put it on the PATH.", error.Message);
    }

    [Fact]
    public void Knows_where_the_installers_put_go() => Assert.Equal(
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Go", "bin", "go.exe"),
            "/usr/local/go/bin/go",
            "/opt/homebrew/bin/go",
        ],
        GoEngine.UsualPlaces());

    [Fact]
    public void Filters_become_engine_arguments()
    {
        var filter = new MutationFilter { IncludeFiles = ["a.go", "b/*.go"], ExcludeFiles = ["c.go"], ExcludeMutators = ["string.*", "bool.negate"] };

        Assert.Equal(
            ["--mutate", "a.go", "--mutate", "b/*.go", "--mutate", "!c.go", "--exclude-mutator", "string.*", "--exclude-mutator", "bool.negate"],
            GoEngine.FilterArguments(filter));
    }

    [Fact]
    public void Processes_ignore_the_workspace_and_an_outer_run_and_find_go()
    {
        string go = Path.Combine(_root, "sdk", "go");

        Dictionary<string, string?> environment = new GoEngine("core", go).ProcessEnvironment();

        Assert.Equal(["GOWORK", "MUTATE_ACTIVE", "MUTATE_COVERAGE", "PATH"], environment.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("off", environment["GOWORK"]);
        Assert.Null(environment["MUTATE_ACTIVE"]);
        Assert.Null(environment["MUTATE_COVERAGE"]);
        Assert.Equal(Path.Combine(_root, "sdk") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), environment["PATH"]);
    }

    [Fact]
    public async Task A_failed_engine_reports_its_error_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "half", Error = "\n  no such module \n", ExitCode = 2 });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new GoEngine(core.FilePath, "go").RunCoreAsync(["x"], _root, TestContext.Current.CancellationToken));

        Assert.Equal("mutate-go-core failed: no such module", error.Message);
    }

    [Fact]
    public async Task The_engine_runs_in_the_given_folder_and_returns_its_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer\n", Error = "a warning" });

        Assert.Equal("answer\n", await new GoEngine(core.FilePath, "go").RunCoreAsync(["one", "two words"], _root, TestContext.Current.CancellationToken));

        FakeCall call = Assert.Single(core.Calls);
        Assert.Equal(["one", "two words"], call.Arguments);
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(call.Directory));
        Assert.Equal("off", call.Variables["GOWORK"]);
    }

    [Fact]
    public async Task The_engine_does_not_come_back_to_the_callers_context()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer" });

        Assert.Equal("answer", await new CallersContext().CheckAsync(() => new GoEngine(core.FilePath, "go").RunCoreAsync(["one"], _root, TestContext.Current.CancellationToken)));
    }
}
