using System.Diagnostics;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace MutateNet.Dashboard;

/// <summary>
/// <c>mutate-dashboard service install|uninstall|start|stop|status</c>: runs the dashboard in the background with the
/// system's own service manager (Windows services, systemd or launchd).
/// </summary>
internal static class ServiceCommand
{
    /// <summary>The service's name in every service manager.</summary>
    public const string ServiceName = "mutate-dashboard";

    /// <summary>Exit codes of <c>service status</c>, as systemctl has them.</summary>
    public const int StatusStopped = 3;
    public const int StatusNotInstalled = 4;

    /// <summary>The exit code of <c>install</c> and <c>start</c> in a container or on a system without a known service manager.</summary>
    public const int NoServiceManager = 5;

    /// <summary>Only this machine can open the dashboard until the user picks another address.</summary>
    public const string DefaultUrls = "http://localhost:5080";

    private const string Usage = """
        Usage: mutate-dashboard service <command>

          install [--urls <urls>] [--no-start]   Run the dashboard in the background and start it with the machine.
                                                 Run it again after an upgrade: settings and reports are kept.
          uninstall [--purge]                    Remove the service; --purge deletes its settings and reports too.
          start | stop                           Start or stop the installed service.
          status                                 Exit code 0: running, 3: stopped, 4: not installed.

        All but status need an elevated terminal (Windows) or sudo.
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        IServiceManager? manager = Current();
        if (manager is null)
        {
            error.WriteLine("This system has no service manager that mutate-dashboard knows (Windows services, systemd, launchd). Run 'mutate-dashboard' itself, or the container image.");
            return args switch
            {
                ["uninstall" or "stop", ..] => 0,
                ["status", ..] => StatusNotInstalled,
                _ => NoServiceManager,
            };
        }

        return Run(args, manager, Environment.IsPrivilegedProcess, ProgramPath(), output, error);
    }

    /// <summary>Tells why the dashboard did not start or stopped: on the console, and for a Windows service in the event log.</summary>
    public static void ReportFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Console.Error.WriteLine($"mutate-dashboard failed: {exception.Message}");
        if (OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService())
        {
            EventLog.WriteEntry(ServiceName, exception.ToString(), EventLogEntryType.Error);
        }
    }

    internal static int Run(string[] args, IServiceManager manager, bool elevated, string? program, TextWriter output, TextWriter error)
    {
        if (!TryParse(args, out string command, out string? urls, out bool start, out bool purge))
        {
            error.WriteLine(Usage);
            return 2;
        }

        if (command == "status")
        {
            ServiceState state = manager.GetState();
            output.WriteLine(state switch
            {
                ServiceState.Running => $"{ServiceName} is running.",
                ServiceState.Stopped => $"{ServiceName} is installed but not running.",
                _ => $"{ServiceName} is not installed.",
            });
            return state switch { ServiceState.Running => 0, ServiceState.Stopped => StatusStopped, _ => StatusNotInstalled };
        }

        if (!elevated)
        {
            error.WriteLine($"'service {command}' needs administrator rights: use an elevated terminal on Windows, or sudo.");
            return 1;
        }

        try
        {
            switch (command)
            {
                case "install":
                    if (program is null)
                    {
                        error.WriteLine("Install the service from the published mutate-dashboard program, not through 'dotnet run' or 'dotnet mutate-dashboard.dll'.");
                        return 1;
                    }

                    Install(manager, program, urls, start, output);
                    return 0;

                case "uninstall":
                    Uninstall(manager, purge, output);
                    return 0;

                // Installers stop the service before they replace its files, whether or not there is one.
                case "stop" when manager.GetState() == ServiceState.NotInstalled:
                    output.WriteLine($"{ServiceName} is not installed.");
                    return 0;

                case "stop":
                    manager.Stop();
                    output.WriteLine($"{ServiceName} is stopped.");
                    return 0;

                default:
                    if (manager.GetState() == ServiceState.NotInstalled)
                    {
                        error.WriteLine($"{ServiceName} is not installed. Run 'mutate-dashboard service install' first.");
                        return StatusNotInstalled;
                    }

                    manager.Start();
                    output.WriteLine($"{ServiceName} is started.");
                    return 0;
            }
        }
        catch (Exception ex) when (ex is ServiceException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void Install(IServiceManager manager, string program, string? urls, bool start, TextWriter output)
    {
        if (manager.GetState() == ServiceState.Running)
        {
            manager.Stop();
        }

        string? newKey = ServiceSettings.Write(manager.Paths, urls);
        manager.Install(program);
        output.WriteLine($"{ServiceName} is installed: {ServiceSettings.ReadUrls(manager.Paths)}");
        output.WriteLine($"  Settings: {manager.Paths.SettingsFile}");
        output.WriteLine($"  Reports:  {manager.Paths.Database}");
        if (newKey is not null)
        {
            // Before the start, which can fail (a port in use): the key is not stored anywhere.
            output.WriteLine($"  Upload key (shown only now; MUTATE_DASHBOARD_API_KEY for uploads): {newKey}");
        }

        if (start)
        {
            manager.Start();
            output.WriteLine($"{ServiceName} is started.");
        }
    }

    private static void Uninstall(IServiceManager manager, bool purge, TextWriter output)
    {
        if (manager.GetState() == ServiceState.NotInstalled)
        {
            output.WriteLine($"{ServiceName} is not installed.");
        }
        else
        {
            manager.Uninstall();
            output.WriteLine($"{ServiceName} is removed.");
        }

        foreach (string folder in new[] { manager.Paths.SettingsDirectory, manager.Paths.DataDirectory })
        {
            // On Windows and macOS the data is inside the settings folder, and gone with it.
            if (!Directory.Exists(folder))
            {
                continue;
            }

            if (purge)
            {
                Delete(folder);
            }

            output.WriteLine($"  {(purge ? "Deleted" : "Kept")}: {folder}");
        }
    }

    // A process that is just ending can hold its files a little longer than its service exists.
    private static void Delete(string folder)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && watch.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(250);
            }
        }
    }

    private static bool TryParse(string[] args, out string command, out string? urls, out bool start, out bool purge)
    {
        command = args.Length > 0 ? args[0] : "";
        urls = null;
        start = true;
        purge = false;
        if (command is not ("install" or "uninstall" or "start" or "stop" or "status"))
        {
            return false;
        }

        for (int i = 1; i < args.Length; i++)
        {
            switch (command, args[i])
            {
                case ("install", "--urls") when i + 1 < args.Length:
                    urls = args[++i];
                    break;
                case ("install", "--no-start"):
                    start = false;
                    break;
                case ("uninstall", "--purge"):
                    purge = true;
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private static IServiceManager? Current()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsServiceManager(new CommandRunner());
        }

        if (OperatingSystem.IsMacOS())
        {
            return new LaunchdServiceManager(new CommandRunner());
        }

        // systemd's own test for "this machine was booted with systemd" (sd_booted).
        return Directory.Exists("/run/systemd/system") ? new SystemdServiceManager(new CommandRunner()) : null;
    }

    // The program itself, not the link on the PATH that started it; null under the dotnet host.
    private static string? ProgramPath()
    {
        if (Environment.ProcessPath is not { } path || Path.GetFileNameWithoutExtension(path) == "dotnet")
        {
            return null;
        }

        return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
    }
}
