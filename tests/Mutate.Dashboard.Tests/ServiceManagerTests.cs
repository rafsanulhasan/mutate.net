using MutateNet.Testing;

namespace MutateNet.Dashboard.Tests;

/// <summary>The commands each service manager gets, and what is read from its answers.</summary>
public sealed class ServiceManagerTests : IDisposable
{
    private const string Program = "/opt/tools/mutate-dashboard";

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-dashboard-").FullName;
    private readonly FakeRunner _runner = new();
    private readonly List<string> _events = [];
    private readonly List<TimeSpan> _waits = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WindowsServiceManager Windows(bool eventSource = false) => new(
        _runner.Mock,
        new EventSources(source => { _events.Add($"Exists {source}"); return eventSource; }, (source, log) => _events.Add($"Create {source} in {log}"), source => _events.Add($"Delete {source}")),
        _root) { Sleep = _waits.Add };

    // What 'sc.exe query' and 'queryex' print.
    private static (int ExitCode, string Output) Query(int state, int processId = 0) =>
        (0, $"\r\nSERVICE_NAME: mutate-dashboard \r\n        TYPE               : 10  WIN32_OWN_PROCESS  \r\n        STATE              : {state}  WORDS \r\n                                (STOPPABLE, NOT_PAUSABLE, ACCEPTS_SHUTDOWN)\r\n        WIN32_EXIT_CODE    : 0  (0x0)\r\n        PID                : {processId}\r\n        FLAGS              : \r\n");

    [Fact]
    public void Systemd_installs_for_a_user_of_its_own()
    {
        var manager = new SystemdServiceManager(_runner.Mock, _root);
        string settings = Path.Combine(_root, "etc", "mutate-dashboard"), data = Path.Combine(_root, "var/lib", "mutate-dashboard");
        manager.Paths.ShouldBe(new ServicePaths(settings, data));
        _runner.Answers["id -u mutate-dashboard"] = (1, "no such user");

        manager.Install("/opt/a\\b\"$HOME/mutate-dashboard");

        string[] setup =
        [
            $"chown -R root:mutate-dashboard {settings}",
            $"chmod 750 {settings}",
            $"chmod 640 {manager.Paths.SettingsFile}",
            $"chown -R mutate-dashboard:mutate-dashboard {data}",
            $"chmod 750 {data}",
            "systemctl daemon-reload",
            "systemctl enable --quiet mutate-dashboard.service",
        ];
        Assert.Multiple(
            () => _runner.Calls.ShouldBe(["id -u mutate-dashboard", $"useradd --system --user-group --no-create-home --home-dir {data} --shell /usr/sbin/nologin mutate-dashboard", .. setup]),
            () => File.ReadAllText(Path.Combine(_root, "etc/systemd/system/mutate-dashboard.service")).ShouldContain("\nExecStart=\"/opt/a\\\\b\\\"$$HOME/mutate-dashboard\" --settings ", Case.Sensitive));

        // The user is there on the next installation.
        _runner.Answers.Clear();
        _runner.Calls.Clear();
        manager.Install(Program);
        _runner.Calls.ShouldBe(["id -u mutate-dashboard", .. setup]);
    }

    [Fact]
    public void Systemd_starts_stops_and_removes_the_unit()
    {
        var manager = new SystemdServiceManager(_runner.Mock, _root);
        manager.Install(Program);
        _runner.Calls.Clear();

        _runner.Answers["systemctl is-active --quiet mutate-dashboard.service"] = (3, "");
        manager.GetState().ShouldBe(ServiceState.Stopped);
        manager.Start();
        manager.Stop();
        manager.Uninstall();

        Assert.Multiple(
            () => _runner.Calls.ShouldBe([
                    "systemctl is-active --quiet mutate-dashboard.service",
                    "systemctl reset-failed mutate-dashboard.service",
                    "systemctl restart mutate-dashboard.service",
                    "systemctl stop mutate-dashboard.service",
                    "systemctl disable --now --quiet mutate-dashboard.service",
                    "systemctl daemon-reload",
                ]),
            () => manager.GetState().ShouldBe(ServiceState.NotInstalled));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(4, false)]
    [InlineData(7, true)]
    public void A_Windows_service_that_does_not_run_is_stopped(int state, bool stopped)
    {
        _runner.Query = () => (0, $"        TYPE               : 10  X\r\n        STATE              : {state}  X\r\n");
        IServiceManager manager = new WindowsServiceManager(_runner.Mock, EventSources.System, _root);

        Assert.Multiple(
            () => Should.NotThrow(manager.GetState).ShouldBe(stopped ? ServiceState.Stopped : ServiceState.Running),
            () => manager.Note!.ShouldBeNull());
    }

    [Fact]
    public void Systemd_runs_a_users_dashboard_without_root()
    {
        var folders = new UserFolders(_root, Path.Combine(_root, "config"), Path.Combine(_root, "100% data"));
        var manager = new SystemdServiceManager(_runner.Mock, home: folders);
        string settings = Path.Combine(folders.Settings, "mutate-dashboard"), data = Path.Combine(folders.Data, "mutate-dashboard");
        Assert.Multiple(
            () => manager.Paths.ShouldBe(new ServicePaths(settings, data)),
            () => manager.Note!.ShouldContain("loginctl enable-linger", Case.Sensitive),
            () => new SystemdServiceManager(_runner.Mock, _root).Note.ShouldBeNull());

        manager.Install(Program);

        string unit = File.ReadAllText(Path.Combine(folders.Settings, "systemd/user/mutate-dashboard.service"));
        Assert.Multiple(
            () => unit.ShouldContain($"\nExecStart=\"{Program}\" --settings ", Case.Sensitive),
            () => unit.ReplaceLineEndings("\n").ShouldContain($"\nWorkingDirectory={data.Replace("%", "%%", StringComparison.Ordinal)}\n", Case.Sensitive),
            () => unit.ShouldContain("\nWantedBy=default.target", Case.Sensitive),
            // A user's systemd can neither switch users nor, everywhere, build a sandbox.
            () => unit.ShouldNotContain("\nUser=", Case.Sensitive),
            () => unit.ShouldNotContain("Protect", Case.Sensitive),
            () => manager.GetState().ShouldBe(ServiceState.Running));
        manager.Start();
        manager.Stop();
        manager.Uninstall();
        Assert.Multiple(
            () => manager.GetState().ShouldBe(ServiceState.NotInstalled),
            () => _runner.Calls.ShouldBe([
                    $"chmod 700 {settings} {data}",
                    "systemctl --user daemon-reload",
                    "systemctl --user enable --quiet mutate-dashboard.service",
                    "systemctl --user is-active --quiet mutate-dashboard.service",
                    "systemctl --user reset-failed mutate-dashboard.service",
                    "systemctl --user restart mutate-dashboard.service",
                    "systemctl --user stop mutate-dashboard.service",
                    "systemctl --user disable --now --quiet mutate-dashboard.service",
                    "systemctl --user daemon-reload",
                ]));
    }

    [Fact]
    public void Launchd_runs_a_users_dashboard_as_an_agent()
    {
        _runner.Answers["id -u"] = (0, "501");
        _runner.Answers["launchctl print gui/501/net.mutate.dashboard"] = (113, "");
        var manager = new LaunchdServiceManager(_runner.Mock, _root, forUser: true);
        string settings = Path.Combine(_root, "Library/Application Support", "mutate-dashboard"), logs = Path.Combine(_root, "Library/Logs", "mutate-dashboard");
        string plist = Path.Combine(_root, "Library/LaunchAgents", "net.mutate.dashboard.plist");
        Assert.Multiple(
            () => manager.Paths.ShouldBe(new ServicePaths(settings, Path.Combine(settings, "data"))),
            () => manager.Note!.ShouldBe("It starts when you sign in, and stops when you sign out."),
            () => new LaunchdServiceManager(_runner.Mock, _root).Note.ShouldBeNull());

        manager.Install(Program);
        manager.Start();

        Assert.Multiple(
            () => _runner.Calls.Where(c => c != "id -u").ShouldBe([
                    $"chmod 700 {settings} {logs}",
                    $"chmod 644 {plist}",
                    "launchctl enable gui/501/net.mutate.dashboard",
                    "launchctl print gui/501/net.mutate.dashboard",
                    $"launchctl bootstrap gui/501 {plist}",
                ]),
            () => File.ReadAllText(plist).ShouldNotContain("UserName", Case.Sensitive),
            () => File.ReadAllText(plist).ShouldContain("<key>RunAtLoad</key>", Case.Sensitive));
    }

    [Fact]
    public void Launchd_installs_a_daemon_that_only_root_can_change()
    {
        var manager = new LaunchdServiceManager(_runner.Mock, _root);
        string settings = Path.Combine(_root, "Library/Application Support", "mutate-dashboard"), logs = Path.Combine(_root, "Library/Logs", "mutate-dashboard");
        string plist = Path.Combine(_root, "Library/LaunchDaemons", "net.mutate.dashboard.plist");
        manager.Paths.ShouldBe(new ServicePaths(settings, Path.Combine(settings, "data")));

        manager.Install("/opt/R&D/mutate-dashboard");

        Assert.Multiple(
            () => _runner.Calls.ShouldBe([
                    $"chown root:_www {settings} {manager.Paths.SettingsFile}",
                    $"chmod 750 {settings}",
                    $"chmod 640 {manager.Paths.SettingsFile}",
                    $"chown -R _www:_www {manager.Paths.DataDirectory} {logs}",
                    $"chown root:wheel {plist}",
                    $"chmod 644 {plist}",
                    "launchctl enable system/net.mutate.dashboard",
                ]),
            () => Directory.Exists(logs).ShouldBeTrue(),
            () => Assert.Equal($"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                  <dict>
                    <key>Label</key>
                    <string>net.mutate.dashboard</string>
                    <key>ProgramArguments</key>
                    <array>
                      <string>/opt/R&amp;D/mutate-dashboard</string>
                      <string>--settings</string>
                      <string>{manager.Paths.SettingsFile}</string>
                    </array>
                    <key>UserName</key>
                    <string>_www</string>
                    <key>WorkingDirectory</key>
                    <string>{manager.Paths.DataDirectory}</string>
                    <key>RunAtLoad</key>
                    <true />
                    <key>KeepAlive</key>
                    <true />
                    <key>StandardOutPath</key>
                    <string>{Path.Combine(logs, "dashboard.log")}</string>
                    <key>StandardErrorPath</key>
                    <string>{Path.Combine(logs, "dashboard.log")}</string>
                  </dict>
                </plist>

                """, File.ReadAllText(plist), ignoreLineEndingDifferences: true));
    }

    [Fact]
    public void Launchd_loads_and_unloads_the_daemon()
    {
        const string print = "launchctl print system/net.mutate.dashboard";
        var manager = new LaunchdServiceManager(_runner.Mock, _root);
        Assert.Multiple(
            () => manager.GetState().ShouldBe(ServiceState.NotInstalled),
            () => _runner.Calls.ShouldBeEmpty());
        manager.Install(Program);
        foreach ((int exitCode, string output, ServiceState state) in new[] { (0, "state = running", ServiceState.Running), (0, "state = waiting", ServiceState.Stopped), (113, "state = running", ServiceState.Stopped) })
        {
            _runner.Answers[print] = (exitCode, output);
            manager.GetState().ShouldBe(state);
        }

        // Not loaded: there is nothing to unload.
        _runner.Calls.Clear();
        manager.Stop();
        _runner.Calls.ShouldBe([print]);

        _runner.Answers.Clear();
        _runner.Calls.Clear();
        manager.Uninstall();
        Assert.Multiple(
            () => _runner.Calls.ShouldBe([print, "launchctl bootout system/net.mutate.dashboard"]),
            () => manager.GetState().ShouldBe(ServiceState.NotInstalled));
    }

    [Theory]
    [InlineData(1060, false, "create")]
    [InlineData(0, true, "config")]
    public void Windows_installs_a_service_with_an_account_of_its_own(int query, bool eventSource, string verb)
    {
        _runner.Answers["sc.exe query mutate-dashboard"] = query == 0 ? Query(1) : (query, "");
        WindowsServiceManager manager = Windows(eventSource);
        string settings = Path.Combine(_root, "mutate-dashboard"), program = Path.Combine(_root, "tools", "mutate-dashboard.exe");
        Assert.Equal(new ServicePaths(settings, Path.Combine(settings, "data")), manager.Paths);

        manager.Install(program);

        Assert.Equal(
            [
                "sc.exe query mutate-dashboard",
                $"sc.exe {verb} mutate-dashboard binPath= \"{program}\" --settings \"{manager.Paths.SettingsFile}\" obj= NT SERVICE\\mutate-dashboard start= delayed-auto DisplayName= mutate.net dashboard",
                "sc.exe description mutate-dashboard Keeps mutate.net mutation testing reports and shows them in the browser.",
                "sc.exe failure mutate-dashboard reset= 86400 actions= restart/5000/restart/5000/restart/60000",
                $"icacls.exe {settings} /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F NT SERVICE\\mutate-dashboard:(OI)(CI)M /Q",
                $"icacls.exe {Path.GetDirectoryName(program)} /grant NT SERVICE\\mutate-dashboard:(OI)(CI)RX /Q",
            ], _runner.Calls);
        Assert.Equal(eventSource ? ["Exists mutate-dashboard"] : ["Exists mutate-dashboard", "Create mutate-dashboard in Application"], _events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Windows_removes_the_service_and_its_event_source(bool eventSource)
    {
        _runner.Answers["sc.exe stop mutate-dashboard"] = (1062, "");

        Windows(eventSource).Uninstall();

        Assert.Equal(["sc.exe queryex mutate-dashboard", "sc.exe stop mutate-dashboard", "sc.exe delete mutate-dashboard"], _runner.Calls);
        Assert.Equal(eventSource ? ["Exists mutate-dashboard", "Delete mutate-dashboard"] : ["Exists mutate-dashboard"], _events);
    }

    [Fact]
    public void Windows_keeps_its_files_in_ProgramData() =>
        new WindowsServiceManager(_runner.Mock, EventSources.System).Paths.SettingsDirectory.ShouldBe(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "mutate-dashboard"));

    private void States(params int[] states)
    {
        var queue = new Queue<int>(states);
        _runner.Query = () => Query(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
    }

    [Fact]
    public void Windows_starts_the_service_and_watches_it_for_two_seconds()
    {
        States(2, 2, 4);

        Windows().Start();

        Assert.Equal("sc.exe start mutate-dashboard", _runner.Calls[0]);
        // Two waits until it runs, and then eight times a quarter of a second.
        Assert.Equal(11, _runner.Calls.Count(c => c == "sc.exe query mutate-dashboard"));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(250), 10), _waits);
    }

    [Fact]
    public void Windows_gives_up_on_a_service_that_does_not_get_there_in_a_minute()
    {
        States(2);

        Assert.Equal("The service did not start. Look in the Windows event log (Application, source mutate-dashboard).", Assert.Throws<ServiceException>(Windows().Start).Message);
        Assert.Equal(241, _waits.Count);
    }

    [Fact]
    public void Windows_reports_a_service_that_stops_once_it_runs()
    {
        States(4, 4, 1);

        Assert.StartsWith("The service did not start.", Assert.Throws<ServiceException>(Windows().Start).Message, StringComparison.Ordinal);
        Assert.Equal(2, _waits.Count);
    }

    [Fact]
    public void Windows_waits_until_the_service_has_stopped()
    {
        // 1 is where it goes, so only a start fails there.
        States(3, 1);
        Windows().Stop();
        Assert.Single(_waits);

        States(3);
        Assert.StartsWith("The service did not stop.", Assert.Throws<ServiceException>(Windows().Stop).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_says_why_a_service_does_not_stop()
    {
        _runner.Answers["sc.exe stop mutate-dashboard"] = (5, "Access is denied.");

        Assert.Equal("The service did not stop (exit code 5). Access is denied.", Assert.Throws<ServiceException>(Windows().Stop).Message);
    }

    [Theory]
    [InlineData(5, "        TYPE : 10\r\n        STATE : 4", "'sc.exe query mutate-dashboard' failed with exit code 5.         TYPE : 10\r\n        STATE : 4")]
    [InlineData(0, "        TYPE : 10", "'sc.exe query mutate-dashboard' failed with exit code 0.         TYPE : 10")]
    [InlineData(5, "", "'sc.exe query mutate-dashboard' failed with exit code 5.")]
    public void Windows_says_when_it_cannot_tell_the_state(int exitCode, string output, string message)
    {
        _runner.Answers["sc.exe query mutate-dashboard"] = (exitCode, output);

        Assert.Equal(message, Assert.Throws<ServiceException>(() => Windows().GetState()).Message);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void Windows_waits_for_the_process_of_a_stopped_service_to_end(int queryExitCode, bool waits)
    {
        using var program = new FakeCommand(new FakeAnswer { DelayMilliseconds = waits ? 500 : 5000 });
        using var process = System.Diagnostics.Process.Start(program.FilePath);
        try
        {
            _runner.Answers["sc.exe queryex mutate-dashboard"] = (queryExitCode, Query(4, process.Id).Output);
            States(1);

            Windows().Stop();

            Assert.Equal(waits, process.HasExited);
        }
        finally
        {
            process.Kill();
            process.WaitForExit();
        }
    }

    [Fact]
    public void Windows_stops_a_service_whose_process_is_already_gone()
    {
        _runner.Answers["sc.exe queryex mutate-dashboard"] = Query(4, int.MaxValue);
        States(1);

        Windows().Stop();

        Assert.Equal(["sc.exe queryex mutate-dashboard", "sc.exe stop mutate-dashboard", "sc.exe query mutate-dashboard"], _runner.Calls);
    }

    [Fact]
    public void Commands_return_their_exit_code_and_all_they_wrote()
    {
        using var program = new FakeCommand(new FakeAnswer { Output = "\nout ", Error = "err\n", ExitCode = 3 });
        var runner = new CommandRunner();

        Assert.Equal((3, "out err"), runner.Run(program.FilePath, "a b", "c"));

        Assert.Equal(["a b", "c"], Assert.Single(program.Calls).Arguments);
        Assert.Equal($"'{program.FilePath} x y' failed with exit code 3. out err", Assert.Throws<ServiceException>(() => runner.Check(program.FilePath, "x", "y")).Message);
        program.Answer(new FakeAnswer { Error = " ", ExitCode = 4 });
        Assert.Equal($"'{program.FilePath} x' failed with exit code 4.", Assert.Throws<ServiceException>(() => runner.Check(program.FilePath, "x")).Message);
        program.Answer(new FakeAnswer());
        runner.Check(program.FilePath, "x");
    }

    [Fact]
    public void A_missing_command_is_named()
    {
        string missing = Path.Combine(_root, "missing");

        Assert.StartsWith($"{missing} could not be run: ", Assert.Throws<ServiceException>(() => new CommandRunner().Run(missing)).Message, StringComparison.Ordinal);
    }
}
