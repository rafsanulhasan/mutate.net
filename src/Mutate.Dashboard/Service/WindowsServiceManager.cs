using System.Diagnostics;

namespace MutateNet.Dashboard;

/// <summary>Windows: a service that runs as its own virtual account, <c>NT SERVICE\mutate-dashboard</c>.</summary>
internal sealed class WindowsServiceManager(ICommandRunner runner, string? programData = null) : IServiceManager
{
    private const string Name = ServiceCommand.ServiceName;
    private const string Account = @"NT SERVICE\" + Name;
    private const int ServiceDoesNotExist = 1060;
    private const int ServiceNotActive = 1062;
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(60);

    public ServicePaths Paths { get; } = FromProgramData(programData ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    // Wait between looks at a service that is starting or stopping.
    internal TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    // How long a started service must stay up. Windows calls it running before it listens, so a port in use shows only then.
    internal TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(2);

    public ServiceState GetState() => QueryState() switch
    {
        null => ServiceState.NotInstalled,
        4 => ServiceState.Running,
        _ => ServiceState.Stopped,
    };

    public void Install(string program)
    {
        string command = $"\"{program}\" {DashboardApp.SettingsOption} \"{Paths.SettingsFile}\"";
        string verb = QueryState() is null ? "create" : "config";
        runner.Check("sc.exe", verb, Name, "binPath=", command, "obj=", Account, "start=", "delayed-auto", "DisplayName=", "mutate.net dashboard");
        runner.Check("sc.exe", "description", Name, "Keeps mutate.net mutation testing reports and shows them in the browser.");
        runner.Check("sc.exe", "failure", Name, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/60000");

        // The account exists once the service does. Only it, SYSTEM and administrators (named by SID, since their names
        // are translated) see the settings and reports, and it may read the program wherever that was installed.
        runner.Check("icacls.exe", Paths.SettingsDirectory, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", $"{Account}:(OI)(CI)M", "/Q");
        runner.Check("icacls.exe", Path.GetDirectoryName(program)!, "/grant", $"{Account}:(OI)(CI)RX", "/Q");

        if (OperatingSystem.IsWindows() && !EventLog.SourceExists(Name))
        {
            // Only an administrator can create it, so the service could not do this itself.
            EventLog.CreateEventSource(Name, "Application");
        }
    }

    public void Uninstall()
    {
        Stop();
        runner.Check("sc.exe", "delete", Name);
        if (OperatingSystem.IsWindows() && EventLog.SourceExists(Name))
        {
            EventLog.DeleteEventSource(Name);
        }
    }

    public void Start()
    {
        runner.Check("sc.exe", "start", Name);
        WaitFor(4, "start");
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < SettleTime)
        {
            Thread.Sleep(PollInterval);
            if (QueryState() != 4)
            {
                throw Failed("start");
            }
        }
    }

    public void Stop()
    {
        using Process? process = FindProcess();
        (int exitCode, string output) = runner.Run("sc.exe", "stop", Name);
        if (exitCode == ServiceNotActive)
        {
            return;
        }

        if (exitCode != 0)
        {
            throw new ServiceException($"The service did not stop (exit code {exitCode}). {output}");
        }

        WaitFor(1, "stop");

        // The service is stopped a moment before its process has ended and let go of the program's files.
        process?.WaitForExit(s_timeout);
    }

    private static ServicePaths FromProgramData(string folder)
    {
        string directory = Path.Combine(folder, Name);
        return new ServicePaths(directory, Path.Combine(directory, "data"));
    }

    private Process? FindProcess()
    {
        // The process id is the last "name : number" line whose number is decimal; FLAGS after it has none.
        (int exitCode, string output) = runner.Run("sc.exe", "queryex", Name);
        int id = exitCode == 0 ? Numbers(output).LastOrDefault() : 0;
        try
        {
            return id > 0 ? Process.GetProcessById(id) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private void WaitFor(int state, string verb)
    {
        var watch = Stopwatch.StartNew();
        while (QueryState() is { } now && now != state)
        {
            // Stopped again while starting: it failed.
            if ((state == 4 && now == 1) || watch.Elapsed > s_timeout)
            {
                throw Failed(verb);
            }

            Thread.Sleep(PollInterval);
        }
    }

    private static int[] Numbers(string output) =>
        [.. output.Split('\n')
            .Select(line => line.Split(':', 2))
            .Where(parts => parts.Length == 2)
            .Select(parts => parts[1].Trim().Split(' ')[0])
            .Select(text => int.TryParse(text, out int number) ? number : -1)
            .Where(number => number >= 0)];

    private static ServiceException Failed(string verb) =>
        new($"The service did not {verb}. Look in the Windows event log (Application, source {Name}).");

    // The number after STATE (1 stopped, 2 starting, 3 stopping, 4 running): the words around it can be translated.
    private int? QueryState()
    {
        (int exitCode, string output) = runner.Run("sc.exe", "query", Name);
        if (exitCode == ServiceDoesNotExist)
        {
            return null;
        }

        // TYPE is the first "name : number" line and STATE the second.
        int[] numbers = Numbers(output);
        return exitCode == 0 && numbers.Length > 1
            ? numbers[1]
            : throw new ServiceException($"'sc.exe query {Name}' failed with exit code {exitCode}. {output}".TrimEnd());
    }
}
