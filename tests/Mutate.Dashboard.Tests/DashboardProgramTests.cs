using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace MutateNet.Dashboard.Tests;

/// <summary>The command line: in process, and once as the program itself.</summary>
public sealed class DashboardProgramTests : IDisposable
{
    private static readonly string s_program = Path.Combine(AppContext.BaseDirectory, "mutate-dashboard.dll");

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-dashboard-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly List<(string Source, string Message)> _events = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private DashboardProgram Program(bool windowsService = false) =>
        new(_output, _error, windowsService, (source, message) => _events.Add((source, message)));

    [Fact]
    public async Task Hash_key_prints_the_form_for_the_settings()
    {
        Assert.Equal(0, await Program().RunAsync(["hash-key", "secret"], null));

        Assert.Equal("sha256:2bb80d537b1da3e38bd30361aa855686bde0eacd7162fef6a25fe97bf527a25b" + Environment.NewLine, _output.ToString());
        Assert.Empty(_error.ToString());
    }

    [Fact]
    public async Task Service_commands_go_to_the_service_manager()
    {
        // One without an installed dashboard, never the machine's own: whoever runs these tests can have one there.
        foreach ((string[] args, bool user, bool mayChange, int expected) in new[]
        {
            (new[] { "service", "status" }, false, false, ServiceCommand.StatusNotInstalled),
            (["service", "start"], false, false, 1),
            (["service", "start"], false, true, ServiceCommand.StatusNotInstalled),
            (["service", "start", "--user"], true, true, ServiceCommand.StatusNotInstalled),
        })
        {
            var asked = new List<bool>();
            var manager = new FakeManager(_root);
            var program = new DashboardProgram(_output, _error, windowsService: false, (_, _) => { })
            {
                Services = forUser => { asked.Add(forUser); return (manager.Mock, mayChange); },
            };

            int exitCode = await program.RunAsync(args, null);

            Assert.Multiple(
                () => exitCode.ShouldBe(expected, string.Join(' ', args)),
                () => asked.ShouldBe([user]),
                () => manager.Calls.ShouldBeEmpty());
        }
    }

    [Fact]
    public void A_users_commands_need_no_administrator() =>
        Program().Services(true).MayChange.ShouldBeTrue();

    [Theory]
    [InlineData(null, "http://127.0.0.1:8080/health")]
    [InlineData("5000", "http://127.0.0.1:5000/health")]
    [InlineData(" 5001 ;5002", "http://127.0.0.1:5001/health")]
    [InlineData("5003,5004", "http://127.0.0.1:5003/health")]
    public void The_health_check_asks_the_first_port(string? ports, string address) =>
        Assert.Equal(address, DashboardProgram.HealthAddress(ports).AbsoluteUri);

    [Theory]
    [InlineData(200, 0)]
    [InlineData(503, 1)]
    public async Task The_health_check_answers_with_its_exit_code(int status, int exitCode)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();
        app.MapGet("/health", () => Results.StatusCode(status));
        await app.StartAsync(Token);
        string port = new Uri(app.Urls.Single()).Port.ToString(CultureInfo.InvariantCulture);

        Assert.Equal(exitCode, await Program().RunAsync(["--health-check"], port));

        // The container image gives the port in the environment.
        using Process process = Process.Start(new ProcessStartInfo("dotnet", [s_program, "--health-check"]) { Environment = { ["ASPNETCORE_HTTP_PORTS"] = port } })!;
        await process.WaitForExitAsync(Token);
        Assert.Equal(exitCode, process.ExitCode);
    }

    [Fact]
    public async Task Nobody_answering_is_not_healthy()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/health");

        // It accepts the connection and says nothing. The client's own limit would be 100 seconds.
        Assert.False(await DashboardProgram.IsHealthyAsync(address, TimeSpan.FromMilliseconds(100)).WaitAsync(TimeSpan.FromSeconds(5), Token));

        listener.Stop();
        Assert.False(await DashboardProgram.IsHealthyAsync(address, TimeSpan.FromSeconds(20)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_dashboard_that_does_not_start_says_why_and_a_windows_service_in_the_event_log_too(bool windowsService)
    {
        Assert.Equal(1, await Program(windowsService).RunAsync(["--settings"], null));

        Assert.Equal("mutate-dashboard failed: --settings needs a file." + Environment.NewLine, _error.ToString());
        if (windowsService)
        {
            (string source, string message) = Assert.Single(_events);
            Assert.Equal("mutate-dashboard", source);
            Assert.StartsWith("System.ArgumentException: --settings needs a file.", message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(_events);
        }
    }

    [Fact]
    public async Task Without_a_console_it_writes_to_a_file()
    {
        string log = Path.Combine(_root, "dashboard.log");
        await File.WriteAllTextAsync(log, "the last start's", Token);
        var info = new ProcessStartInfo("dotnet", [s_program, "--log-file", log, "--urls", "not an address", "--contentRoot", _root]) { RedirectStandardOutput = true, RedirectStandardError = true };
        WithoutSettings(info);

        using Process process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(Token), error = process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);

        Assert.Equal(1, process.ExitCode);
        Assert.Equal("", await output + await error);
        string written = await File.ReadAllTextAsync(log, Token);
        Assert.StartsWith("warn: ", written, StringComparison.Ordinal);
        Assert.Contains("Reports are stored in ", written, StringComparison.Ordinal);
        Assert.Contains("mutate-dashboard failed: ", written, StringComparison.Ordinal);
        Assert.Null(DashboardProgram.OpenLog(["--log-file"]));
        Assert.Null(DashboardProgram.OpenLog([]));
    }

    /// <summary>
    /// Leaves the dashboard's settings out of what a new process inherits: tests that run at the same time set some
    /// for this whole process, and the machine may have its own.
    /// </summary>
    private static void WithoutSettings(ProcessStartInfo info)
    {
        foreach (string name in info.Environment.Keys.Where(name => name.StartsWith("Dashboard__", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            info.Environment.Remove(name);
        }
    }

    [Fact]
    public async Task The_log_can_be_read_while_it_is_written()
    {
        string log = Path.Combine(_root, "open.log");
        await using TextWriter writer = DashboardProgram.OpenLog(["--log-file", log])!;
        writer.Write("one");

        await using var reading = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var text = new StreamReader(reading);
        (await text.ReadToEndAsync(Token)).ShouldBe("one");
        Should.NotThrow(() => File.Delete(log));
    }

    [Fact]
    public async Task Started_by_systemd_it_says_when_it_listens_and_when_it_stops()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "systemd is a Linux service manager.");
        string address = Path.Combine(_root, "notify");
        using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(address));
        var info = new ProcessStartInfo("dotnet", [s_program, "--urls", "http://127.0.0.1:0", "--contentRoot", _root])
        {
            Environment = { ["NOTIFY_SOCKET"] = address, ["INVOCATION_ID"] = "1" },
            RedirectStandardOutput = true,
        };
        using Process process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(Token);
        try
        {
            byte[] buffer = new byte[256];
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            Task<int> ready = socket.ReceiveAsync(buffer, limit.Token).AsTask();
            Assert.Same(ready, await Task.WhenAny(ready, process.WaitForExitAsync(limit.Token)));
            Assert.Equal("READY=1", Encoding.UTF8.GetString(buffer, 0, await ready));

            using Process kill = Process.Start("kill", ["-TERM", process.Id.ToString(CultureInfo.InvariantCulture)]);
            Assert.Equal("STOPPING=1", Encoding.UTF8.GetString(buffer, 0, await socket.ReceiveAsync(buffer, limit.Token)));
            await process.WaitForExitAsync(limit.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            process.Kill();
        }

        Assert.Contains("Reports are stored in ", await output, StringComparison.Ordinal);
    }
}
