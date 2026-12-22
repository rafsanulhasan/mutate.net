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

        Assert.Equal(expected, ServiceCommand.Run(["status"], manager, elevated: false, null, TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public void Changes_need_administrator_rights_and_the_published_program()
    {
        var manager = new FakeManager(_root);

        Assert.Equal(1, ServiceCommand.Run(["install"], manager, elevated: false, "/opt/mutate-dashboard", TextWriter.Null, TextWriter.Null));
        Assert.Equal(1, ServiceCommand.Run(["install"], manager, elevated: true, null, TextWriter.Null, TextWriter.Null));
        Assert.Empty(manager.Calls);
    }

    [Theory]
    [InlineData]
    [InlineData("restart")]
    [InlineData("install", "--purge")]
    [InlineData("install", "--urls")]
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
        var manager = new SystemdServiceManager(runner, _root);
        ServiceSettings.Write(manager.Paths, null);
        Assert.Equal(ServiceState.NotInstalled, manager.GetState());

        manager.Install("/opt/my 100% tools/mutate-dashboard");

        string unit = File.ReadAllText(Path.Combine(_root, "etc/systemd/system/mutate-dashboard.service"));
        Assert.Contains($"ExecStart=\"/opt/my 100%% tools/mutate-dashboard\" --settings \"{manager.Paths.SettingsFile.Replace("\\", "\\\\", StringComparison.Ordinal)}\"", unit, StringComparison.Ordinal);
        Assert.Contains("User=mutate-dashboard", unit, StringComparison.Ordinal);
        Assert.Equal(["systemctl daemon-reload", "systemctl enable --quiet mutate-dashboard.service"], runner.Calls[^2..]);
        Assert.Equal(ServiceState.Running, manager.GetState());

        manager.Uninstall();
        Assert.Equal(ServiceState.NotInstalled, manager.GetState());
    }

    [Fact]
    public void Launchd_gets_a_daemon_that_runs_the_program_with_its_settings()
    {
        var runner = new FakeRunner { Answers = { ["launchctl print system/net.mutate.dashboard"] = (0, "\tstate = running") } };
        var manager = new LaunchdServiceManager(runner, _root);
        ServiceSettings.Write(manager.Paths, null);

        manager.Install("/opt/R&D/mutate-dashboard");

        // The DOCTYPE names Apple's DTD, which is not fetched.
        using var reader = System.Xml.XmlReader.Create(Path.Combine(_root, "Library/LaunchDaemons/net.mutate.dashboard.plist"),
            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore });
        XElement plist = XDocument.Load(reader).Root!;
        Assert.Equal(["/opt/R&D/mutate-dashboard", "--settings", manager.Paths.SettingsFile], plist.Descendants("array").Single().Elements().Select(e => e.Value));
        Assert.Equal(ServiceState.Running, manager.GetState());

        manager.Start();
        Assert.Equal("launchctl bootout system/net.mutate.dashboard", runner.Calls[^2]);
        Assert.StartsWith("launchctl bootstrap system ", runner.Calls[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_creates_the_service_once_and_then_updates_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Would touch this machine's event log sources.");
        var runner = new FakeRunner { Answers = { ["sc.exe query mutate-dashboard"] = (1060, "") } };
        var manager = new WindowsServiceManager(runner, _root);
        string program = Path.Combine(_root, "Program Files", "mutate-dashboard.exe");
        Assert.Equal(ServiceState.NotInstalled, manager.GetState());

        manager.Install(program);

        Assert.Contains($"sc.exe create mutate-dashboard binPath= \"{program}\" --settings \"{manager.Paths.SettingsFile}\" obj= NT SERVICE\\mutate-dashboard start= delayed-auto DisplayName= mutate.net dashboard", runner.Calls);

        runner.Answers["sc.exe query mutate-dashboard"] = (0, Query(4, "RUNNING"));
        Assert.Equal(ServiceState.Running, manager.GetState());
        manager.Install(program);
        Assert.Contains(runner.Calls, c => c.StartsWith("sc.exe config mutate-dashboard ", StringComparison.Ordinal));
    }

    [Fact]
    public void Windows_reports_a_service_that_stops_while_starting()
    {
        var runner = new FakeRunner { Answers = { ["sc.exe query mutate-dashboard"] = (0, Query(1, "STOPPED")) } };
        var manager = new WindowsServiceManager(runner, _root) { PollInterval = TimeSpan.Zero };

        Assert.Contains("did not start", Assert.Throws<ServiceException>(manager.Start).Message, StringComparison.Ordinal);
        manager.Stop();
    }

    [Fact]
    public void Windows_reports_a_service_that_stops_right_after_it_started()
    {
        var states = new Queue<int>([4, 4, 1]);
        var runner = new FakeRunner { Query = () => (0, Query(states.Dequeue(), "STATE")) };
        var manager = new WindowsServiceManager(runner, _root) { PollInterval = TimeSpan.Zero, SettleTime = TimeSpan.FromMinutes(1) };

        Assert.Contains("did not start", Assert.Throws<ServiceException>(manager.Start).Message, StringComparison.Ordinal);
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

    // What 'sc.exe query' prints.
    private static string Query(int state, string name) =>
        $"\r\nSERVICE_NAME: mutate-dashboard \r\n        TYPE               : 10  WIN32_OWN_PROCESS  \r\n        STATE              : {state}  {name} \r\n        WIN32_EXIT_CODE    : 0  (0x0)\r\n";

    private static JsonNode Settings(IServiceManager manager) => JsonNode.Parse(File.ReadAllText(manager.Paths.SettingsFile))!;

    private static (int ExitCode, string Output, string Error) Run(IServiceManager manager, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = ServiceCommand.Run(args, manager, elevated: true, "/opt/mutate-dashboard", output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    private sealed class FakeManager(string root) : IServiceManager
    {
        public List<string> Calls { get; } = [];

        public ServiceState State { get; set; }

        public string? StartError { get; init; }

        public ServicePaths Paths { get; init; } = new(Path.Combine(root, "settings"), Path.Combine(root, "data"));

        public ServiceState GetState() => State;

        public void Install(string program) => Calls.Add($"Install {program}");

        public void Uninstall() => Calls.Add("Uninstall");

        public void Start()
        {
            Calls.Add("Start");
            if (StartError is not null)
            {
                throw new ServiceException(StartError);
            }
        }

        public void Stop() => Calls.Add("Stop");
    }

    /// <summary>Records commands; every one succeeds unless it has an answer here.</summary>
    private sealed class FakeRunner : ICommandRunner
    {
        public Dictionary<string, (int ExitCode, string Output)> Answers { get; } = [];

        /// <summary>Answers 'sc.exe query', for a state that changes.</summary>
        public Func<(int ExitCode, string Output)>? Query { get; init; }

        public List<string> Calls { get; } = [];

        public (int ExitCode, string Output) Run(string file, params string[] args)
        {
            string call = $"{file} {string.Join(' ', args)}";
            Calls.Add(call);
            return Query is not null && args[0] == "query" ? Query() : Answers.GetValueOrDefault(call, (0, ""));
        }
    }
}
