namespace MutateNet.Dashboard;

/// <summary>The <c>mutate-dashboard</c> command line.</summary>
/// <param name="output">The console's output.</param>
/// <param name="error">The console's error output.</param>
/// <param name="windowsService">True when Windows' service manager started the process.</param>
/// <param name="writeEvent">Writes an error to the Windows event log: the source and the message.</param>
internal sealed class DashboardProgram(TextWriter output, TextWriter error, bool windowsService, Action<string, string> writeEvent)
{
    /// <summary>Names a file to write to instead of the console.</summary>
    public const string LogFileOption = "--log-file";

    /// <summary>Runs a command, or the dashboard until it is stopped, and returns the exit code.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="ports">The ports the container image listens on (<c>ASPNETCORE_HTTP_PORTS</c>).</param>
    public async Task<int> RunAsync(string[] args, string? ports)
    {
        switch (args)
        {
            // 'mutate-dashboard hash-key <key>' prints the sha256 form of a key, to put in configuration instead of the key.
            case ["hash-key", var key]:
                output.WriteLine(ApiKeyValidator.HashForConfig(key));
                return 0;

            // 'mutate-dashboard --health-check' asks a running dashboard on this machine for /health: the container
            // health check, since the ASP.NET Core image has no curl.
            case ["--health-check"]:
                return await IsHealthyAsync(HealthAddress(ports), TimeSpan.FromSeconds(5)).ConfigureAwait(false) ? 0 : 1;

            // 'mutate-dashboard service install' and friends: run it in the background, started with the machine.
            case ["service", .. var serviceArgs]:
                bool user = serviceArgs.Contains(ServiceCommand.UserOption);
                return ServiceCommand.Run([.. serviceArgs.Where(a => a != ServiceCommand.UserOption)],
                    user ? ServiceCommand.UserManagerOf(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), UserFolders.Current)
                        : ServiceCommand.ManagerOf(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS()),
                    user || Environment.IsPrivilegedProcess, ServiceCommand.ProgramPath(Environment.ProcessPath), output, error);
        }

        using TextWriter? log = OpenLog(args);
        if (log is not null)
        {
            // The console's logger writes there too.
            Console.SetOut(log);
            Console.SetError(log);
        }

        try
        {
            WebApplication app = await DashboardApp.BuildAsync(DashboardApp.CreateBuilder(args)).ConfigureAwait(false);
            await app.RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            // A port in use, unreadable settings: say so and exit. Left unhandled, Windows' crash reporting would keep the
            // failed process alive for seconds, with its files locked and its service still "running".
            (log ?? error).WriteLine($"mutate-dashboard failed: {ex.Message}");
            if (windowsService)
            {
                writeEvent(ServiceCommand.ServiceName, ex.ToString());
            }

            return 1;
        }
    }

    /// <summary>
    /// The file of <c>--log-file &lt;file&gt;</c>, for a dashboard without a console. Each start replaces the last one's log,
    /// so that it does not grow forever.
    /// </summary>
    internal static TextWriter? OpenLog(string[] args)
    {
        int at = Array.IndexOf(args, LogFileOption);
        return at < 0 || at + 1 == args.Length ? null
            : TextWriter.Synchronized(new StreamWriter(new FileStream(args[at + 1], FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { AutoFlush = true });
    }

    /// <summary>The health endpoint on the first of the ports; without any, on the container image's default.</summary>
    internal static Uri HealthAddress(string? ports) => new($"http://127.0.0.1:{(ports ?? "8080").Split(';', ',')[0].Trim()}/health");

    /// <summary>Whether a dashboard answers there within the limit.</summary>
    internal static async Task<bool> IsHealthyAsync(Uri address, TimeSpan limit)
    {
        using var client = new HttpClient { Timeout = limit };
        try
        {
            using HttpResponseMessage response = await client.GetAsync(address).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }
}
