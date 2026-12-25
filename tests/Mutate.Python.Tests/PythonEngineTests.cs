using System.Runtime.InteropServices;
using MutateNet.Core;
using MutateNet.Testing;

namespace MutateNet.Python.Tests;

public sealed class PythonEngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-engine-").FullName;
    private readonly Dictionary<string, string?> _variables = [];

    private static string CoreName => OperatingSystem.IsWindows() ? "mutate-py-core.exe" : "mutate-py-core";

    private static string PythonName => OperatingSystem.IsWindows() ? "python.exe" : "python3";

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(params string[] parts)
    {
        string path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private PythonEngine Locate() => PythonEngine.Locate(Path.Combine(_root, "project"), _variables.GetValueOrDefault, Path.Combine(_root, "tool", "bin"));

    [Fact]
    public void Variables_name_the_engine_and_python()
    {
        string core = Touch("elsewhere", "core");
        string python = Touch("elsewhere", "my-python");
        Touch("project", ".venv", "Scripts", "python.exe");
        Touch("project", ".venv", "bin", "python");
        _variables["MUTATE_PY_CORE"] = Path.Combine(_root, "elsewhere", "..", "elsewhere", "core");
        _variables["MUTATE_PYTHON"] = Path.Combine(_root, "elsewhere", "..", "elsewhere", "my-python");

        Assert.Equal(new PythonEngine(core, python), Locate());
    }

    [Theory]
    [InlineData("MUTATE_PY_CORE")]
    [InlineData("MUTATE_PYTHON")]
    public void A_variable_that_names_no_file_is_an_error(string variable)
    {
        Touch("project", ".venv", "Scripts", "python.exe");
        Touch("project", ".venv", "bin", "python");
        Touch("rust", "mutate-py-core", "target", "release", CoreName);
        string missing = Path.Combine(_root, "missing");
        _variables[variable] = missing;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal($"{variable} points to {missing}, which does not exist.", error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_the_variable_the_shipped_engine_comes_before_one_built_in_the_repository(string? configured)
    {
        _variables["MUTATE_PY_CORE"] = configured;
        _variables["MUTATE_PYTHON"] = Touch("python");
        string built = Touch("rust", "mutate-py-core", "target", "release", CoreName);
        Assert.Equal(built, Locate().CorePath);

        string shipped = Touch("tool", "bin", "python", "native", RuntimeInformation.RuntimeIdentifier, CoreName);
        Assert.Equal(shipped, Locate().CorePath);
    }

    [Fact]
    public void A_missing_engine_says_how_to_get_it()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal("The Python engine (mutate-py-core) was not found. Build rust/mutate-py-core, or set MUTATE_PY_CORE.", error.Message);
    }

    [Fact]
    public void Python_comes_from_the_projects_environment_or_else_the_path()
    {
        _variables["MUTATE_PY_CORE"] = Touch("core");
        _variables["MUTATE_PYTHON"] = "";
        string onPath = Touch("path", PythonName);
        _variables["PATH"] = string.Join(Path.PathSeparator, Path.Combine(_root, "empty"), Path.Combine(_root, "path"));
        Assert.Equal(onPath, Locate().PythonPath);

        string inEnvironment = OperatingSystem.IsWindows() ? Touch("project", "venv", "Scripts", "python.exe") : Touch("project", "venv", "bin", "python");
        Assert.Equal(inEnvironment, Locate().PythonPath);
    }

    [Fact]
    public void Missing_python_says_how_to_get_it()
    {
        _variables["MUTATE_PY_CORE"] = Touch("core");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(Locate);

        Assert.Equal("Python was not found. Create a virtual environment in the project (.venv), put python on the PATH, or set MUTATE_PYTHON.", error.Message);
    }

    [Fact]
    public void Looks_for_python_where_each_platform_has_it()
    {
        Assert.Equal(
            [
                Path.Combine("shop", ".venv", "Scripts", "python.exe"),
                Path.Combine("shop", "venv", "Scripts", "python.exe"),
                Path.Combine("a b", "python.exe"),
                Path.Combine("a b", "python3.exe"),
                Path.Combine("c", "python.exe"),
                Path.Combine("c", "python3.exe"),
            ],
            PythonEngine.Candidates("shop", ["\"a b\"", "c"], windows: true));
        Assert.Equal(
            [Path.Combine("shop", ".venv", "bin", "python"), Path.Combine("shop", "venv", "bin", "python"), Path.Combine("a", "python3"), Path.Combine("a", "python")],
            PythonEngine.Candidates("shop", ["a"], windows: false));
    }

    [Fact]
    public void Filters_become_engine_arguments()
    {
        var filter = new MutationFilter { IncludeFiles = ["a.py", "b/*.py"], ExcludeFiles = ["c.py"], ExcludeMutators = ["string.*", "bool.negate"] };

        Assert.Equal(
            ["--mutate", "a.py", "--mutate", "b/*.py", "--mutate", "!c.py", "--exclude-mutator", "string.*", "--exclude-mutator", "bool.negate"],
            PythonEngine.FilterArguments(filter));
    }

    [Fact]
    public async Task The_engine_runs_in_the_given_folder_and_returns_its_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer\n", Error = "a warning" });

        Assert.Equal("answer\n", await new PythonEngine(core.FilePath, "python").RunCoreAsync(["one", "two words"], _root, TestContext.Current.CancellationToken));

        FakeCall call = Assert.Single(core.Calls);
        Assert.Equal(["one", "two words"], call.Arguments);
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(call.Directory));
    }

    [Fact]
    public async Task A_failed_engine_reports_its_error_output()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "half", Error = "\n  no such project \n", ExitCode = 2 });

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new PythonEngine(core.FilePath, "python").RunCoreAsync(["x"], _root, TestContext.Current.CancellationToken));

        Assert.Equal("mutate-py-core failed: no such project", error.Message);
    }

    [Fact]
    public async Task The_engine_does_not_come_back_to_the_callers_context()
    {
        using var core = new FakeCommand(new FakeAnswer { Output = "answer" });

        Assert.Equal("answer", await new CallersContext().CheckAsync(() => new PythonEngine(core.FilePath, "python").RunCoreAsync(["one"], _root, TestContext.Current.CancellationToken)));
    }
}
