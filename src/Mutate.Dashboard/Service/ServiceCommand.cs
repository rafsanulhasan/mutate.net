using System.Diagnostics.CodeAnalysis;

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
                  [--key-file <file>]            Write the first install's upload key to this file instead of showing it.
          uninstall [--purge]                    Remove the service; --purge deletes its settings and reports too.
          start | stop                           Start or stop the installed service.
          status                                 Exit code 0: running, 3: stopped, 4: not installed.

        All but status need an elevated terminal (Windows) or sudo. With --user after the command none does: the
        dashboard is then yours alone, and runs while you are signed in.
        """;

    /// <summary>The option that runs the dashboard for the current user only, which needs no administrator.</summary>
    public const string UserOption = "--user";

    /// <param name="args">The command, without <see cref="UserOption"/>.</param>
    /// <param name="manager">The service manager of the machine or the user; null on a system without one.</param>
    /// <param name="allowed">Whether this process may change it: an administrator the machine's, everyone their own.</param>
    /// <param name="program">The program to run in the background.</param>
    /// <param name="output">The console's output.</param>
    /// <param name="error">The console's error output.</param>
    public static int Run(string[] args, IServiceManager? manager, bool allowed, string? program, TextWriter output, TextWriter error)
    {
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

        if (!TryParse(args, out string? command, out string? urls, out string? keyFile, out bool start, out bool purge))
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

        if (!allowed)
        {
            error.WriteLine($"'service {command}' needs administrator rights: use an elevated terminal on Windows, or sudo. Add {UserOption} to do it for your own account, without them.");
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

                    Install(manager, program, urls, keyFile, start, output);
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
                        error.WriteLine($"{ServiceName} is not installed. Run 'mutate-dashboard service install' first, with {UserOption} for your own account.");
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

    private static void Install(IServiceManager manager, string program, string? urls, string? keyFile, bool start, TextWriter output)
    {
        if (manager.GetState() == ServiceState.Running)
        {
            manager.Stop();
        }

        string? newKey = ServiceSettings.Write(manager.Paths, urls);
        try
        {
            if (newKey is not null && keyFile is not null)
            {
                WriteKey(keyFile, newKey);
            }

            manager.Install(program);
        }
        catch (Exception ex) when (newKey is not null && ex is (ServiceException or IOException or UnauthorizedAccessException))
        {
            // Nobody has seen the key: the next try makes another.
            File.Delete(manager.Paths.SettingsFile);
            throw;
        }

        output.WriteLine($"{ServiceName} is installed: {ServiceSettings.ReadUrls(manager.Paths)}");
        output.WriteLine($"  Settings: {manager.Paths.SettingsFile}");
        output.WriteLine($"  Reports:  {manager.Paths.Database}");
        if (newKey is not null)
        {
            // Before the start, which can fail (a port in use): the key is not stored anywhere.
            output.WriteLine(keyFile is null
                ? $"  Upload key (shown only now; MUTATE_DASHBOARD_API_KEY for uploads): {newKey}"
                : $"  Upload key: in {keyFile}. Store it somewhere safe and delete the file.");
        }

        if (start)
        {
            manager.Start();
            output.WriteLine($"{ServiceName} is started.");
        }

        if (manager.Note is not null)
        {
            output.WriteLine(manager.Note);
        }
    }

    // For installers without a console. Nobody but the user can read it, as with the settings of a user's own dashboard.
    private static void WriteKey(string file, string key)
    {
        string path = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Delete(path);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var writer = new StreamWriter(path, options);
        writer.WriteLine("Upload key of the mutate.net dashboard (MUTATE_DASHBOARD_API_KEY for uploads). Store it somewhere safe and delete this file.");
        writer.WriteLine(key);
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
                Delete(folder, Thread.Sleep);
            }

            output.WriteLine($"  {(purge ? "Deleted" : "Kept")}: {folder}");
        }
    }

    // A process that is just ending can hold its files a little longer than its service exists.
    internal static void Delete(string folder, Action<TimeSpan> wait)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 40)
            {
                wait(TimeSpan.FromMilliseconds(250));
            }
        }
    }

    private static bool TryParse(string[] args, [NotNullWhen(true)] out string? command, out string? urls, out string? keyFile, out bool start, out bool purge)
    {
        command = args.FirstOrDefault();
        urls = null;
        keyFile = null;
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
                case ("install", "--key-file") when i + 1 < args.Length:
                    keyFile = args[++i];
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

    /// <summary>The service manager of a Windows, macOS or other system whose files are under <paramref name="root"/>, or null when it has none.</summary>
    public static IServiceManager? ManagerOf(bool windows, bool macOS, string root = "/") =>
        windows ? new WindowsServiceManager(new CommandRunner(), EventSources.System)
        : macOS ? new LaunchdServiceManager(new CommandRunner(), root)
        // systemd's own test for "this machine was booted with systemd" (sd_booted).
        : Directory.Exists(Path.Combine(root, "run/systemd/system")) ? new SystemdServiceManager(new CommandRunner(), root)
        : null;

    /// <summary>The same for the current user's own background programs.</summary>
    public static IServiceManager? UserManagerOf(bool windows, bool macOS, UserFolders folders, string root = "/") =>
        windows ? new WindowsSignInManager(WindowsSession.Current, folders.Data)
        : macOS ? new LaunchdServiceManager(new CommandRunner(), folders.Home, forUser: true)
        : Directory.Exists(Path.Combine(root, "run/systemd/system")) ? new SystemdServiceManager(new CommandRunner(), root, folders)
        : null;

    /// <summary>The service manager for one user or the whole machine, and whether it may be changed: a user's own needs no administrator rights.</summary>
    internal static (IServiceManager? Manager, bool MayChange) For(bool user, bool privileged, bool windows, bool macOS, UserFolders folders, string root = "/") =>
        user ? (UserManagerOf(windows, macOS, folders, root), true) : (ManagerOf(windows, macOS, root), privileged);

    /// <summary>The program itself, not the link on the PATH that started it; null under the dotnet host.</summary>
    public static string? ProgramPath(string? processPath) =>
        processPath is null || Path.GetFileNameWithoutExtension(processPath) == "dotnet" ? null
        : File.ResolveLinkTarget(processPath, returnFinalTarget: true)?.FullName ?? processPath;
}
