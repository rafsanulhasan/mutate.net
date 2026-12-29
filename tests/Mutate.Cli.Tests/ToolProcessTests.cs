using System.Diagnostics;
using System.Text;
using MutateNet.Testing;

namespace MutateNet.Cli.Tests;

/// <summary>The tool as people start it: a process of its own, with its real console, exit code and Ctrl+C.</summary>
public sealed class ToolProcessTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mutate-tool-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>The tool's own executable (what "dotnet mutate" starts), or its assembly run by dotnet.</summary>
    private Process Start(bool executable, Dictionary<string, string> variables, params string[] args)
    {
        string tool = Path.Combine(AppContext.BaseDirectory, "dotnet-mutate");
        ProcessStartInfo info = executable
            ? new ProcessStartInfo(tool + (OperatingSystem.IsWindows() ? ".exe" : ""), args)
            : new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", [tool + ".dll", .. args]);
        info.WorkingDirectory = _folder;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        info.StandardErrorEncoding = Encoding.UTF8;
        foreach ((string name, string value) in variables)
        {
            info.Environment[name] = value;
        }

        return Process.Start(info)!;
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(bool executable, Dictionary<string, string> variables, params string[] args)
    {
        using Process process = Start(executable, variables, args);
        Task<string> error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, output.ReplaceLineEndings("\n"), (await error).ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(true, "\nUsage: dotnet mutate [command]")]
    [InlineData(false, "\nUsage: mutate [command]")]
    public async Task The_help_shows_the_command_that_was_typed(bool executable, string usage)
    {
        (int exit, string output, string error) = await RunAsync(executable, [], "--help");

        Assert.Equal((0, ""), (exit, error));
        Assert.Contains(usage, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Text_is_UTF_8_in_any_locale_and_a_wrong_option_is_exit_code_2()
    {
        (int exit, string output, string error) = await RunAsync(executable: true, new() { ["LC_ALL"] = "en_US.ISO-8859-1" }, "--é漢");

        Assert.Equal((2, ""), (exit, output));
        Assert.StartsWith("Unknown option --é漢.\n", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-INT")]
    [InlineData("-QUIT")]
    [InlineData("-TERM")]
    [InlineData("-HUP")]
    public async Task A_signal_to_stop_ends_the_run_as_incomplete(string signal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows Ctrl+C goes to every process of the console, the tests too.");
        using var engine = new FakeCommand(new FakeAnswer { DelayMilliseconds = 60_000 });
        await File.WriteAllTextAsync(Path.Combine(_folder, "pyproject.toml"), "", TestContext.Current.CancellationToken);
        using Process process = Start(executable: true, new() { ["MUTATE_PY_CORE"] = engine.FilePath, ["MUTATE_PYTHON"] = engine.FilePath }, "run", "--project", "pyproject.toml");
        while (engine.Starts.Count == 0 && !process.HasExited)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        using Process kill = Process.Start("kill", [signal, process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        string error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal((4, "Cancelled. Exiting with code 4.\n"), (process.ExitCode, error));
        Assert.True(await FakeCommand.EndsAsync(engine.Starts[0].ProcessId));
    }
}
