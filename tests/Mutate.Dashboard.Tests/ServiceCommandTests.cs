using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace MutateNet.Dashboard.Tests;

public sealed class ServiceCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mutate-dashboard-tests", Guid.NewGuid().ToString("N"));

    public ServiceCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Install_writes_settings_with_the_hash_of_the_key_it_shows()
    {
        var manager = new FakeManager(_root);

        (int exitCode, string output, _) = Run(manager, "install");

        Assert.Equal(0, exitCode);
        Assert.Equal(["Install /opt/mutate-dashboard", "Start"], manager.Calls);
        string key = output.Split('\n').Single(l => l.Contains("Upload key", StringComparison.Ordinal)).Split(": ")[^1].Trim();
        JsonNode settings = Settings(manager);
        Assert.Equal(ServiceCommand.DefaultUrls, (string?)settings["Urls"]);
        Assert.Equal(manager.Paths.Database, (string?)settings["Dashboard"]!["Database"]);
        Assert.Equal(ApiKeyValidator.HashForConfig(key), (string?)settings["Dashboard"]!["ApiKeys"]![0]);
        Assert.DoesNotContain(key, File.ReadAllText(manager.Paths.SettingsFile), StringComparison.Ordinal);
    }

    [Fact]
    public void Installing_again_keeps_the_settings_and_changes_only_the_address()
    {
        var manager = new FakeManager(_root);
        Run(manager, "install");
        string? hash = (string?)Settings(manager)["Dashboard"]!["ApiKeys"]![0];
        manager.State = ServiceState.Running;
        manager.Calls.Clear();

        (int exitCode, string output, _) = Run(manager, "install", "--urls", "http://*:9000", "--no-start");

        Assert.Equal(0, exitCode);
        Assert.Equal(["Stop", "Install /opt/mutate-dashboard"], manager.Calls);
        Assert.DoesNotContain("Upload key", output, StringComparison.Ordinal);
        Assert.Equal("http://*:9000", (string?)Settings(manager)["Urls"]);
        Assert.Equal(hash, (string?)Settings(manager)["Dashboard"]!["ApiKeys"]![0]);
    }

    [Fact]
    public void The_key_is_shown_even_when_the_service_does_not_start()
    {
        var manager = new FakeManager(_root) { StartError = "port in use" };

        (int exitCode, string output, string error) = Run(manager, "install");

        Assert.Equal(1, exitCode);
        Assert.Contains("Upload key", output, StringComparison.Ordinal);
        Assert.Contains("port in use", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_folder_of_the_file_with_the_key_is_made()
    {
        string file = Path.Combine(_root, "not", "there", "key.txt");

        Run(new FakeManager(_root), "install", "--key-file", file).ExitCode.ShouldBe(0);

        File.ReadAllLines(file).Length.ShouldBe(2);
    }

    [Fact]
    public void The_key_goes_to_a_file_that_only_the_user_can_read()
    {
        var manager = new FakeManager(_root);
        string file = Path.Combine(_root, "new", "first-install.txt");
        // Of an earlier try: anyone could read that one.
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "old");

        (int exitCode, string output, _) = Run(manager, "install", "--key-file", file);

        Assert.Equal(0, exitCode);
        string key = File.ReadAllLines(file)[^1];
        File.ReadAllLines(file).ShouldBe(["Upload key of the mutate.net dashboard (MUTATE_DASHBOARD_API_KEY for uploads). Store it somewhere safe and delete this file.", key]);
        Assert.Equal(ApiKeyValidator.HashForConfig(key), (string?)Settings(manager)["Dashboard"]!["ApiKeys"]![0]);
        Assert.DoesNotContain(key, output, StringComparison.Ordinal);
        Assert.Contains($"Upload key: in {file}.", output, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }

        // An upgrade makes no key, so it leaves the file as it is, also when the user has deleted it.
        File.Delete(file);
        Assert.Equal(0, Run(manager, "install", "--key-file", file).ExitCode);
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_that_cannot_be_written_is_not_kept(bool noAccess)
    {
        var manager = new FakeManager(_root);
        string folder = Path.Combine(_root, "folder");
        string keyFile = Path.Combine(folder, "key.txt");
        if (noAccess)
        {
            Directory.CreateDirectory(keyFile); // a folder cannot be written as a file
        }
        else
        {
            File.WriteAllText(folder, "");
        }

        (int exitCode, _, string error) = Run(manager, "install", "--key-file", keyFile);

        Assert.Multiple(
            () => exitCode.ShouldBe(1),
            () => error.ShouldNotBeEmpty(),
            () => manager.Calls.ShouldBeEmpty(),
            () => File.Exists(manager.Paths.SettingsFile).ShouldBeFalse());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Uninstall_keeps_the_files_unless_purged(bool purge, bool kept)
    {
        var manager = new FakeManager(_root);
        Run(manager, "install");
        manager.State = ServiceState.Stopped;

        int exitCode = Run(manager, purge ? ["uninstall", "--purge"] : ["uninstall"]).ExitCode;

        Assert.Equal(0, exitCode);
        Assert.Equal("Uninstall", manager.Calls[^1]);
        Assert.Equal(kept, File.Exists(manager.Paths.SettingsFile));
        Assert.Equal(kept, Directory.Exists(manager.Paths.DataDirectory));
    }

    [Fact]
    public void Purge_deletes_data_that_is_inside_the_settings_folder()
    {
        var manager = new FakeManager(_root) { Paths = new(Path.Combine(_root, "all"), Path.Combine(_root, "all", "data")) };
        Run(manager, "install");

        Assert.Equal(0, Run(manager, "uninstall", "--purge").ExitCode);
        Assert.False(Directory.Exists(manager.Paths.SettingsDirectory));
    }

    [Theory]
    [InlineData("uninstall", 0)]
    [InlineData("stop", 0)]
    [InlineData("start", 4)]
    [InlineData("status", 4)]
    public void Without_a_service_nothing_is_changed(string command, int expected)
    {
        var manager = new FakeManager(_root);

        Assert.Equal(expected, Run(manager, command).ExitCode);
        Assert.Empty(manager.Calls);
    }

    [Theory]
    [InlineData((int)ServiceState.Running, 0)]
    [InlineData((int)ServiceState.Stopped, 3)]
    [InlineData((int)ServiceState.NotInstalled, 4)]
    public void Status_answers_with_its_exit_code_and_needs_no_rights(int state, int expected)
    {
        var manager = new FakeManager(_root) { State = (ServiceState)state };

        ServiceCommand.Run(["status"], manager.Mock, allowed: false, null, TextWriter.Null, TextWriter.Null).ShouldBe(expected);
    }

    [Fact]
    public void Changes_need_administrator_rights_and_the_published_program()
    {
        var manager = new FakeManager(_root);

        Assert.Multiple(
            () => ServiceCommand.Run(["install"], manager.Mock, allowed: false, "/opt/mutate-dashboard", TextWriter.Null, TextWriter.Null).ShouldBe(1),
            () => ServiceCommand.Run(["install"], manager.Mock, allowed: true, null, TextWriter.Null, TextWriter.Null).ShouldBe(1),
            () => manager.Calls.ShouldBeEmpty());
    }

    [Theory]
    [InlineData]
    [InlineData("restart")]
    [InlineData("install", "--purge")]
    [InlineData("install", "--urls")]
    [InlineData("install", "--key-file")]
    [InlineData("stop", "--no-start")]
    public void Wrong_arguments_show_the_usage(params string[] args)
    {
        (int exitCode, _, string error) = Run(new FakeManager(_root), args);

        Assert.Equal(2, exitCode);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Systemd_gets_a_unit_that_runs_the_program_with_its_settings()
    {
        var runner = new FakeRunner();
        var manager = new SystemdServiceManager(runner.Mock, _root);
        ServiceSettings.Write(manager.Paths, null);
        manager.GetState().ShouldBe(ServiceState.NotInstalled);

        manager.Install("/opt/my 100% tools/mutate-dashboard");

        string unit = File.ReadAllText(Path.Combine(_root, "etc/systemd/system/mutate-dashboard.service"));
        Assert.Multiple(
            () => unit.ShouldContain($"ExecStart=\"/opt/my 100%% tools/mutate-dashboard\" --settings \"{manager.Paths.SettingsFile.Replace("\\", "\\\\", StringComparison.Ordinal)}\"", Case.Sensitive),
            () => unit.ShouldContain("User=mutate-dashboard", Case.Sensitive),
            () => runner.Calls[^2..].ShouldBe(["systemctl daemon-reload", "systemctl enable --quiet mutate-dashboard.service"]),
            () => manager.GetState().ShouldBe(ServiceState.Running));

        manager.Uninstall();
        manager.GetState().ShouldBe(ServiceState.NotInstalled);
    }

    [Fact]
    public void Launchd_gets_a_daemon_that_runs_the_program_with_its_settings()
    {
        var runner = new FakeRunner { Answers = { ["launchctl print system/net.mutate.dashboard"] = (0, "\tstate = running") } };
        var manager = new LaunchdServiceManager(runner.Mock, _root);
        ServiceSettings.Write(manager.Paths, null);

        manager.Install("/opt/R&D/mutate-dashboard");

        // The DOCTYPE names Apple's DTD, which is not fetched.
        using var reader = System.Xml.XmlReader.Create(Path.Combine(_root, "Library/LaunchDaemons/net.mutate.dashboard.plist"),
            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore });
        XElement plist = XDocument.Load(reader).Root!;
        Assert.Multiple(
            () => plist.Descendants("array").Single().Elements().Select(e => e.Value).ShouldBe(["/opt/R&D/mutate-dashboard", "--settings", manager.Paths.SettingsFile]),
            () => manager.GetState().ShouldBe(ServiceState.Running));

        manager.Start();
        Assert.Multiple(
            () => runner.Calls[^2].ShouldBe("launchctl bootout system/net.mutate.dashboard"),
            () => runner.Calls[^1].ShouldStartWith("launchctl bootstrap system ", Case.Sensitive));
    }

    [Fact]
    public void Windows_creates_the_service_once_and_then_updates_it()
    {
        var runner = new FakeRunner { Answers = { ["sc.exe query mutate-dashboard"] = (1060, "") } };
        var manager = new WindowsServiceManager(runner.Mock, NoEvents, _root);
        string program = Path.Combine(_root, "Program Files", "mutate-dashboard.exe");
        manager.GetState().ShouldBe(ServiceState.NotInstalled);

        manager.Install(program);

        runner.Calls.ShouldContain($"sc.exe create mutate-dashboard binPath= \"{program}\" --settings \"{manager.Paths.SettingsFile}\" obj= NT SERVICE\\mutate-dashboard start= delayed-auto DisplayName= mutate.net dashboard");

        runner.Answers["sc.exe query mutate-dashboard"] = (0, Query(4, "RUNNING"));
        manager.GetState().ShouldBe(ServiceState.Running);
        manager.Install(program);
        runner.Calls.ShouldContain(c => c.StartsWith("sc.exe config mutate-dashboard ", StringComparison.Ordinal));
    }

    [Fact]
    public void Windows_reports_a_service_that_stops_while_starting()
    {
        var runner = new FakeRunner { Answers = { ["sc.exe query mutate-dashboard"] = (0, Query(1, "STOPPED")) } };
        var manager = new WindowsServiceManager(runner.Mock, NoEvents, _root) { Sleep = _ => { } };

        Assert.Multiple(
            () => Should.Throw<ServiceException>(manager.Start).Message.ShouldContain("did not start", Case.Sensitive),
            () => runner.Calls.ShouldBe(["sc.exe start mutate-dashboard", "sc.exe query mutate-dashboard"]));
        manager.Stop();
    }

    [Fact]
    public void Windows_reports_a_service_that_stops_right_after_it_started()
    {
        var states = new Queue<int>([4, 4, 1]);
        var runner = new FakeRunner { Query = () => (0, Query(states.Dequeue(), "STATE")) };
        var manager = new WindowsServiceManager(runner.Mock, NoEvents, _root) { Sleep = _ => { }, SettleTime = TimeSpan.FromMinutes(1) };

        Should.Throw<ServiceException>(manager.Start).Message.ShouldContain("did not start", Case.Sensitive);
    }

    [Fact]
    public void The_settings_file_is_readable_and_may_have_comments_and_trailing_commas()
    {
        var paths = new ServicePaths(Path.Combine(_root, "settings"), Path.Combine(_root, "data"));
        string key = ServiceSettings.Write(paths, "http://a")!;
        Assert.Equal($$"""
            {
              "Urls": "http://a",
              "Dashboard": {
                "Database": {{System.Text.Json.JsonSerializer.Serialize(paths.Database)}},
                "ApiKeys": [
                  "{{ApiKeyValidator.HashForConfig(key)}}"
                ]
              }
            }

            """, File.ReadAllText(paths.SettingsFile), ignoreLineEndingDifferences: true);

        const string edited = """
            {
              // Behind the proxy.
              "Urls": "http://b",
            }
            """;
        File.WriteAllText(paths.SettingsFile, edited);
        Assert.Multiple(
            () => ServiceSettings.Write(paths, null).ShouldBeNull(),
            () => File.ReadAllText(paths.SettingsFile).ShouldBe(edited),
            () => ServiceSettings.ReadUrls(paths).ShouldBe("http://b"));

        File.WriteAllText(paths.SettingsFile, "{}");
        ServiceSettings.ReadUrls(paths).ShouldBeNull();

        File.WriteAllText(paths.SettingsFile, "[]");
        Should.Throw<System.Text.Json.JsonException>(() => ServiceSettings.ReadUrls(paths)).Message.ShouldBe($"{paths.SettingsFile} is not a JSON object.");
    }

    [Fact]
    public async Task The_settings_file_wins_over_the_defaults_and_loses_to_the_command_line()
    {
        string file = Path.Combine(_root, "settings.json");
        await File.WriteAllTextAsync(file, """{ "Dashboard": { "Database": "/reports/a.db", "Thresholds": { "High": 91, "Low": 50 } } }""", TestContext.Current.CancellationToken);

        WebApplicationBuilder builder = DashboardApp.CreateBuilder(["--settings", file, "--Dashboard:Thresholds:Low", "40"]);
        DashboardOptions options = DashboardOptions.From(builder.Configuration);

        Assert.Equal("/reports/a.db", options.Database);
        Assert.Equal(91, options.HighThreshold);
        Assert.Equal(40, options.LowThreshold);
        Assert.Equal(AppContext.BaseDirectory.TrimEnd('/', '\\'), builder.Environment.ContentRootPath.TrimEnd('/', '\\'));
        Assert.Throws<ArgumentException>(() => DashboardApp.CreateBuilder(["--settings"]));
    }

    [Fact]
    public void Every_command_says_what_it_did()
    {
        var manager = new FakeManager(_root);

        (_, string output, _) = Run(manager, "install", "--urls", "http://*:9000");
        string key = output.Split(": ")[^1].Split('\n')[0].Trim();
        Assert.Matches("^[0-9a-f]{48}$", key);
        Assert.Equal(Text(
            "mutate-dashboard is installed: http://*:9000",
            $"  Settings: {manager.Paths.SettingsFile}",
            $"  Reports:  {manager.Paths.Database}",
            $"  Upload key (shown only now; MUTATE_DASHBOARD_API_KEY for uploads): {key}",
            "mutate-dashboard is started."), output);
        Assert.Equal(Path.Combine(_root, "data", "dashboard.db"), manager.Paths.Database);

        manager.State = ServiceState.Running;
        manager.Calls.Clear();
        Assert.Equal((0, Text("mutate-dashboard is running."), ""), Run(manager, "status"));
        Assert.Equal((0, Text("mutate-dashboard is stopped."), ""), Run(manager, "stop"));
        manager.State = ServiceState.Stopped;
        Assert.Equal((3, Text("mutate-dashboard is installed but not running."), ""), Run(manager, "status"));
        Assert.Equal((0, Text("mutate-dashboard is started."), ""), Run(manager, "start"));
        Assert.Equal((0, Text("mutate-dashboard is removed.", $"  Kept: {manager.Paths.SettingsDirectory}", $"  Kept: {manager.Paths.DataDirectory}"), ""), Run(manager, "uninstall"));
        Assert.Equal(["Stop", "Start", "Uninstall"], manager.Calls);

        manager.State = ServiceState.NotInstalled;
        Assert.Equal((4, Text("mutate-dashboard is not installed."), ""), Run(manager, "status"));
        Assert.Equal((0, Text("mutate-dashboard is not installed."), ""), Run(manager, "stop"));
        Assert.Equal((4, "", Text("mutate-dashboard is not installed. Run 'mutate-dashboard service install' first, with --user for your own account.")), Run(manager, "start"));
        Directory.Delete(manager.Paths.SettingsDirectory, recursive: true);
        Assert.Equal((0, Text("mutate-dashboard is not installed.", $"  Deleted: {manager.Paths.DataDirectory}"), ""), Run(manager, "uninstall", "--purge"));
    }

    [Fact]
    public void Refusals_say_what_is_needed()
    {
        using var error = new StringWriter();

        Assert.Multiple(
            () => ServiceCommand.Run(["stop"], new FakeManager(_root).Mock, allowed: false, "/opt/mutate-dashboard", TextWriter.Null, error).ShouldBe(1),
            () => ServiceCommand.Run(["install"], new FakeManager(_root).Mock, allowed: true, null, TextWriter.Null, error).ShouldBe(1),
            () => error.ToString().ShouldBe(Text(
                "'service stop' needs administrator rights: use an elevated terminal on Windows, or sudo. Add --user to do it for your own account, without them.",
                "Install the service from the published mutate-dashboard program, not through 'dotnet run' or 'dotnet mutate-dashboard.dll'.")));
    }

    [Theory]
    [InlineData("install", 5)]
    [InlineData("start", 5)]
    [InlineData("stop", 0)]
    [InlineData("uninstall", 0)]
    [InlineData("status", 4)]
    public void A_system_without_a_service_manager_has_an_exit_code_for_each_command(string command, int expected)
    {
        using var error = new StringWriter();

        Assert.Equal(expected, ServiceCommand.Run([command], null, allowed: true, "/opt/mutate-dashboard", TextWriter.Null, error));

        Assert.Equal(Text("This system has no service manager that mutate-dashboard knows (Windows services, systemd, launchd). Run 'mutate-dashboard' itself, or the container image."), error.ToString());
    }

    [Fact]
    public void Each_system_has_its_service_manager()
    {
        Assert.IsType<WindowsServiceManager>(ServiceCommand.ManagerOf(windows: true, macOS: false, _root));
        Assert.Equal(Path.Combine(_root, "Library/Application Support", "mutate-dashboard"), Assert.IsType<LaunchdServiceManager>(ServiceCommand.ManagerOf(windows: false, macOS: true, _root)).Paths.SettingsDirectory);
        Assert.Null(ServiceCommand.ManagerOf(windows: false, macOS: false, _root));

        Directory.CreateDirectory(Path.Combine(_root, "run", "systemd", "system"));

        Assert.Equal(Path.Combine(_root, "etc", "mutate-dashboard"), Assert.IsType<SystemdServiceManager>(ServiceCommand.ManagerOf(windows: false, macOS: false, _root)).Paths.SettingsDirectory);
    }

    [Fact]
    public void Each_system_has_a_manager_for_one_user()
    {
        var folders = new UserFolders(Path.Combine(_root, "me"), Path.Combine(_root, "me", "settings"), Path.Combine(_root, "me", "data"));
        IServiceManager? Manager(bool windows, bool macOS) => ServiceCommand.UserManagerOf(windows, macOS, folders, _root);

        Assert.Equal(Path.Combine(folders.Data, "mutate-dashboard"), Assert.IsType<WindowsSignInManager>(Manager(windows: true, macOS: false)).Paths.SettingsDirectory);
        LaunchdServiceManager agent = Assert.IsType<LaunchdServiceManager>(Manager(windows: false, macOS: true));
        Assert.Equal(Path.Combine(folders.Home, "Library/Application Support", "mutate-dashboard"), agent.Paths.SettingsDirectory);
        Assert.NotNull(agent.Note);
        Assert.Null(Manager(windows: false, macOS: false));

        Directory.CreateDirectory(Path.Combine(_root, "run", "systemd", "system"));

        Assert.Equal(Path.Combine(folders.Settings, "mutate-dashboard"), Assert.IsType<SystemdServiceManager>(Manager(windows: false, macOS: false)).Paths.SettingsDirectory);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    public void Only_the_service_of_the_machine_needs_an_administrator(bool user, bool administrator, bool mayChange)
    {
        var folders = new UserFolders(Path.Combine(_root, "me"), Path.Combine(_root, "me", "settings"), Path.Combine(_root, "me", "data"));

        (IServiceManager? manager, bool may) = ServiceCommand.For(user, administrator, windows: false, macOS: true, folders, _root);

        Assert.Multiple(
            () => may.ShouldBe(mayChange),
            () => manager!.Paths.SettingsDirectory.StartsWith(folders.Home, StringComparison.Ordinal).ShouldBe(user));
    }

    [Fact]
    public void The_users_folders_are_known_before_they_exist()
    {
        UserFolders folders = UserFolders.Current;

        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folders.Home);
        Assert.All([folders.Settings, folders.Data], f => Assert.True(Path.IsPathFullyQualified(f), f));
    }

    [Fact]
    public void A_key_that_nobody_saw_is_made_again()
    {
        var manager = new FakeManager(_root) { InstallError = "no bus" };

        Assert.Equal((1, "", Text("no bus")), Run(manager, "install"));
        Assert.False(File.Exists(manager.Paths.SettingsFile));

        manager.InstallError = null;
        Assert.Contains("Upload key", Run(manager, "install").Output, StringComparison.Ordinal);

        // A key that somebody has is kept.
        manager.InstallError = "no bus";
        Assert.Equal(1, Run(manager, "install").ExitCode);
        Assert.True(File.Exists(manager.Paths.SettingsFile));
    }

    [Fact]
    public void Install_ends_with_when_the_dashboard_runs()
    {
        var manager = new FakeManager(_root) { Note = "While you are signed in." };

        Assert.EndsWith(Text("mutate-dashboard is started.", "While you are signed in."), Run(manager, "install").Output, StringComparison.Ordinal);
    }

    [Fact]
    public void The_service_runs_the_program_itself_and_not_a_link_to_it()
    {
        string program = Path.Combine(_root, "mutate-dashboard");
        File.WriteAllText(program, "");
        Assert.Equal(program, ServiceCommand.ProgramPath(program));
        Assert.Null(ServiceCommand.ProgramPath(null));
        Assert.Null(ServiceCommand.ProgramPath(Path.Combine(_root, "dotnet")));

        // Windows lets only some users make links.
        Assert.SkipWhen(OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess, "This user cannot make symbolic links.");
        string first = Path.Combine(_root, "first"), second = Path.Combine(_root, "second");
        File.CreateSymbolicLink(first, program);
        File.CreateSymbolicLink(second, first);
        Assert.Equal(program, ServiceCommand.ProgramPath(second));
    }

    [Fact]
    public void Deleting_waits_for_files_that_are_still_in_use()
    {
        // A folder that is not there yet fails like one that is in use.
        string folder = Path.Combine(_root, "busy");
        var waits = new List<TimeSpan>();
        ServiceCommand.Delete(folder, wait =>
        {
            waits.Add(wait);
            if (waits.Count == 2)
            {
                Directory.CreateDirectory(folder);
            }
        });
        Assert.False(Directory.Exists(folder));
        Assert.Equal([TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250)], waits);

        waits.Clear();
        Assert.Throws<DirectoryNotFoundException>(() => ServiceCommand.Delete(folder, waits.Add));
        Assert.Equal(39, waits.Count);
    }

    private static string Text(params string[] lines) => string.Concat(lines.Select(l => l + Environment.NewLine));

    // What 'sc.exe query' prints.
    private static string Query(int state, string name) =>
        $"\r\nSERVICE_NAME: mutate-dashboard \r\n        TYPE               : 10  WIN32_OWN_PROCESS  \r\n        STATE              : {state}  {name} \r\n        WIN32_EXIT_CODE    : 0  (0x0)\r\n";

    private static readonly EventSources NoEvents = new(_ => false, (_, _) => { }, _ => { });

    private static JsonNode Settings(FakeManager manager) => JsonNode.Parse(File.ReadAllText(manager.Paths.SettingsFile))!;

    private static (int ExitCode, string Output, string Error) Run(FakeManager manager, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = ServiceCommand.Run(args, manager.Mock, allowed: true, "/opt/mutate-dashboard", output, error);
        return (exitCode, output.ToString(), error.ToString());
    }
}
