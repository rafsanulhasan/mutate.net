using System.Diagnostics;
using System.Runtime.InteropServices;
using MutateNet.Testing;

namespace MutateNet.JavaScript.Tests;

/// <summary>Finding Node.js and the engine, and running them, with a fake Node.js.</summary>
public sealed class NodeProcessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-js-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = [];

    private static string CoreName => OperatingSystem.IsWindows() ? "mutate-js-core.exe" : "mutate-js-core";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private NodeEngine Locate(string? analysis = null) => NodeEngine.Locate(analysis, _variables.GetValueOrDefault, Path.Combine(_root, "tool", "bin"));

    [Fact]
    public void Variables_name_node_the_script_and_the_core()
    {
        string script = Touch("elsewhere", "my.mjs");
        string core = Touch("elsewhere", "core");
        Touch("tool", "bin", "js", "mutate-js.mjs");
        _variables["MUTATE_NODE"] = "/opt/node";
        _variables["MUTATE_JS_ENGINE"] = Path.Combine(_root, "elsewhere", "..", "elsewhere", "my.mjs");
        _variables["MUTATE_JS_CORE"] = Path.Combine(_root, "elsewhere", "..", "elsewhere", "core");

        Assert.Equal(new NodeEngine("/opt/node", script) { CorePath = core }, Locate());
    }

    [Fact]
    public void Node_comes_from_the_path_and_a_shipped_script_before_the_source_tree()
    {
        _variables["MUTATE_NODE"] = "";
        _variables["MUTATE_JS_ENGINE"] = "";
        string source = Touch("js", "src", "cli.mjs");
        Assert.Throws<InvalidOperationException>(() => Locate());

        // Without its npm packages the source cannot run.
        Directory.CreateDirectory(Path.Combine(_root, "js", "node_modules"));
        Assert.Equal(new NodeEngine("node", source), Locate());

        string shipped = Touch("tool", "bin", "js", "mutate-js.mjs");
        Assert.Equal(new NodeEngine("node", shipped), Locate());
    }

    [Fact]
    public void A_missing_script_is_an_error()
    {
        Directory.CreateDirectory(Path.Combine(_root, "js", "node_modules"));
        Assert.Equal(
            "The mutate-js engine was not found next to the tool. Set MUTATE_JS_ENGINE to its mutate-js.mjs.",
            Assert.Throws<InvalidOperationException>(() => Locate()).Message);

        Touch("tool", "bin", "js", "mutate-js.mjs");
        string missing = Path.Combine(_root, "missing");
        _variables["MUTATE_JS_ENGINE"] = missing;
        Assert.Equal($"MUTATE_JS_ENGINE points to {missing}, which does not exist.", Assert.Throws<InvalidOperationException>(() => Locate()).Message);
    }

    [Fact]
    public void A_shipped_core_comes_before_one_built_in_the_repository()
    {
        Touch("tool", "bin", "js", "mutate-js.mjs");
        Assert.Null(Locate().CorePath);

        string built = Touch("rust", "mutate-js-core", "target", "release", CoreName);
        Assert.Equal(built, Locate().CorePath);

        string shipped = Touch("tool", "bin", "js", "native", RuntimeInformation.RuntimeIdentifier, CoreName);
        Assert.Equal(shipped, Locate("rust").CorePath);
        Assert.Null(Locate("babel").CorePath);
        _variables["MUTATE_JS_CORE"] = "";
        Assert.Equal(shipped, Locate().CorePath);
    }

    [Fact]
    public void Problems_with_the_core_say_what_to_do()
    {
        string missing = Path.Combine(_root, "missing");

        Assert.Equal("Unknown JavaScript engine 'v8'. Use rust or babel.", Error("v8", null));
        Assert.Equal($"MUTATE_JS_CORE points to {missing}, which does not exist.", Error(null, missing));
        Assert.Equal(
            $"The Rust JavaScript engine is not built for {RuntimeInformation.RuntimeIdentifier}. Use --js-engine babel, or set MUTATE_JS_CORE to a mutate-js-core binary.",
            Error("rust", null));

        string Error(string? analysis, string? configured) =>
            Assert.Throws<InvalidOperationException>(() => NodeEngine.LocateCore(analysis, configured, _root)).Message;
    }

    [Fact]
    public void The_engine_runs_with_the_chosen_core_and_without_colours()
    {
        ProcessStartInfo info = new NodeEngine("node", "cli.mjs") { CorePath = "core" }.StartInfo("folder", ["one", "two words"]);

        Assert.Equal(("node", "folder", false), (info.FileName, info.WorkingDirectory, info.UseShellExecute));
        Assert.Equal(["cli.mjs", "one", "two words"], info.ArgumentList);
        Assert.Equal(("core", "1", "0"), (info.Environment["MUTATE_JS_CORE"], info.Environment["NO_COLOR"], info.Environment["FORCE_COLOR"]));
        Assert.Throws<ArgumentNullException>("arguments", () => new NodeEngine("node", "cli.mjs").StartInfo(".", null!));
        Assert.Throws<ArgumentNullException>("filter", () => NodeEngine.FilterArguments(".", null!).ToList());
    }

    [Fact]
    public async Task The_engines_output_is_returned_once_it_has_read_its_input()
    {
        using var node = new FakeCommand(new FakeAnswer { Output = "a → b\n", Error = "a warning", Replies = [] });

        Assert.Equal("a → b\n", await new NodeEngine(node.FilePath, "cli.mjs").RunAsync(_root, ["one"], TestContext.Current.CancellationToken));

        FakeCall call = Assert.Single(node.Calls);
        Assert.Equal(["cli.mjs", "one"], call.Arguments);
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(call.Directory));
    }

    [Fact]
    public async Task A_failed_engine_reports_its_error_output()
    {
        using var node = new FakeCommand(new FakeAnswer { Output = "half", Error = "\n  kein → Paket \n", ExitCode = 2 });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new NodeEngine(node.FilePath, "cli.mjs").RunAsync(_root, ["instrument", "x"], TestContext.Current.CancellationToken));

        Assert.Equal("mutate-js instrument failed: kein → Paket", error.Message);
    }

    [Fact]
    public async Task Missing_node_says_how_to_get_it()
    {
        string missing = Path.Combine(_root, "no-node");

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new NodeEngine(missing, "cli.mjs").RunAsync(_root, ["x"], TestContext.Current.CancellationToken));

        Assert.StartsWith($"Could not start Node.js ({missing}): ", error.Message, StringComparison.Ordinal);
        Assert.EndsWith(". Install Node.js 22.12 or later, or set MUTATE_NODE.", error.Message, StringComparison.Ordinal);
        Assert.IsType<System.ComponentModel.Win32Exception>(error.InnerException);
    }
}
