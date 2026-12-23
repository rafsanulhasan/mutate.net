using MutateNet.Testing;

namespace MutateNet.Python.Tests;

/// <summary>Tests that change this process's environment run on their own.</summary>
[CollectionDefinition(nameof(ProcessEnvironment), DisableParallelization = true)]
public sealed class ProcessEnvironment;

[Collection(nameof(ProcessEnvironment))]
public sealed class PythonEnvironmentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-python-environment-").FullName;
    private readonly string? _before = Environment.GetEnvironmentVariable("PYTHONPATH");
    private readonly string? _active = Environment.GetEnvironmentVariable("MUTATE_ACTIVE");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PYTHONPATH", _before);
        Environment.SetEnvironmentVariable("MUTATE_ACTIVE", _active);
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Python_finds_the_runtime_then_the_copy(string? pythonPath)
    {
        Environment.SetEnvironmentVariable("PYTHONPATH", pythonPath);

        Dictionary<string, string?> environment = PythonLanguageModule.Environment(_root, "runtime");

        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["PYTHONPATH"] = "runtime" + Path.PathSeparator + _root,
                ["PYTHONIOENCODING"] = "utf-8",
                ["PYTHONUTF8"] = "1",
                ["MUTATE_ACTIVE"] = null,
                ["MUTATE_COVERAGE"] = null,
                ["MUTATE_WORKER"] = null,
                ["MUTATE_COVERAGE_MODE"] = null,
                ["MUTATE_MAP"] = null,
                ["MUTATE_ROOT"] = null,
            },
            environment);
    }

    [Fact]
    public async Task A_worker_does_not_inherit_the_mutant_of_a_run_around_this_one()
    {
        Environment.SetEnvironmentVariable("MUTATE_ACTIVE", "7");
        using var python = new FakeCommand(new FakeAnswer { Output = "@@mutate {\"ready\":1}\n", Replies = [new FakeReply { Output = "@@mutate {\"killed\":false,\"hitLimit\":false}\n" }] });
        await using var runner = new PythonTestRunner(new PythonTestRunnerOptions
        {
            Engine = new PythonEngine("core", python.FilePath),
            SandboxDirectory = _root,
            RuntimeDirectory = _root,
            CoverageFile = "",
        });

        await runner.RunMutantAsync(1, ["a"], TimeSpan.FromMinutes(1), freshHost: false, TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(python.Starts).Variables.ContainsKey("MUTATE_ACTIVE"));
    }

    [Fact]
    public void The_src_folder_comes_before_the_copy_and_the_callers_path_comes_last()
    {
        string source = Path.Combine(_root, "src");
        Directory.CreateDirectory(source);
        Environment.SetEnvironmentVariable("PYTHONPATH", "mine");

        Assert.Equal(string.Join(Path.PathSeparator, "runtime", source, _root, "mine"), PythonLanguageModule.Environment(_root, "runtime")["PYTHONPATH"]);
    }
}
