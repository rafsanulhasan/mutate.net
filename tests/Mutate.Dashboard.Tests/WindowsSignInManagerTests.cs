using System.Diagnostics;
using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>The dashboard that starts when a Windows user signs in; the session is a fake, so it runs on every system.</summary>
public sealed class WindowsSignInManagerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-dashboard-").FullName;
    private readonly List<string> _calls = [];
    private readonly List<TimeSpan> _waits = [];
    private string? _command;
    private bool _running;
    private bool _startFails;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WindowsSignInManager Manager() => new(
        new WindowsSession(
            () => _command,
            command => _command = command,
            () => _running,
            (program, arguments) => { _calls.Add($"start {program} | {arguments}"); _running = !_startFails; },
            () => { _calls.Add("stop"); _running = false; }),
        _root) { Sleep = _waits.Add };

    private string Settings => Path.Combine(_root, "mutate-dashboard");

    [Fact]
    public void It_runs_the_program_without_a_console_from_the_registry()
    {
        string folder = Path.Combine(_root, "my tools");
        Directory.CreateDirectory(folder);
        string windowless = Path.Combine(folder, "mutate-dashboardw.exe");
        File.WriteAllText(windowless, "");
        WindowsSignInManager manager = Manager();
        Assert.Equal(new ServicePaths(Settings, Path.Combine(Settings, "data")), manager.Paths);
        Assert.Equal("It starts when you sign in, and stops when you sign out.", manager.Note);
        Assert.Equal(ServiceState.NotInstalled, manager.GetState());

        manager.Install(Path.Combine(folder, "mutate-dashboard.exe"));

        string arguments = $"--settings \"{manager.Paths.SettingsFile}\" --log-file \"{Path.Combine(Settings, "dashboard.log")}\"";
        Assert.Equal($"\"{windowless}\" {arguments}", _command);
        Assert.Equal(ServiceState.Stopped, manager.GetState());

        manager.Start();
        Assert.Equal(["stop", $"start {windowless} | {arguments}"], _calls);
        Assert.Equal([TimeSpan.FromSeconds(3)], _waits);
        Assert.Equal(ServiceState.Running, manager.GetState());

        manager.Uninstall();
        Assert.Equal("stop", _calls[^1]);
        Assert.Null(_command);
        Assert.Equal(ServiceState.NotInstalled, manager.GetState());
    }

    [Fact]
    public void An_incomplete_program_folder_is_not_registered()
    {
        string message = Assert.Throws<ServiceException>(() => Manager().Install(Path.Combine(_root, "mutate-dashboard.exe"))).Message;

        Assert.Equal($"{Path.Combine(_root, "mutate-dashboardw.exe")} is missing: extract the whole archive, or install the dashboard again.", message);
        Assert.Null(_command);
    }

    [Fact]
    public void A_dashboard_that_ends_at_once_did_not_start()
    {
        _command = "\"C:\\a b\\mutate-dashboardw.exe\" --settings x";
        _startFails = true;

        Assert.Equal($"The dashboard did not start. Look in {Path.Combine(Settings, "dashboard.log")}.", Assert.Throws<ServiceException>(Manager().Start).Message);
        Assert.Equal("start C:\\a b\\mutate-dashboardw.exe | --settings x", _calls[^1]);
    }

    [Fact]
    public void A_program_that_cannot_be_started_is_named()
    {
        string missing = Path.Combine(_root, "missing.exe");

        Assert.StartsWith($"{missing} could not be started: ", Assert.Throws<ServiceException>(() => WindowsSession.StartProgram(missing, "")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_started_program_gets_its_arguments_and_can_be_found()
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = 60_000 });
        using Process process = Process.Start(program.FilePath);
        try
        {
            Assert.True(WindowsSession.WithProcesses(process.ProcessName, found => found.Any(p => p.Id == process.Id)));
            Assert.False(WindowsSession.WithProcesses("mutate-no-such-program", found => found.Count > 0));
            using var self = Process.GetCurrentProcess();
            Assert.False(WindowsSession.WithProcesses(self.ProcessName, found => found.Any(p => p.Id == self.Id)));
        }
        finally
        {
            process.Kill();
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        program.Answer(new FakeAnswer());
        WindowsSession.StartProgram(program.FilePath, "--settings \"a b\"");
        for (int i = 0; i < 100 && program.Calls.Count < 2; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal(["--settings", "a b"], program.Calls[^1].Arguments);
    }
}
