using System.Xml.Linq;

namespace MutateNet.Dashboard;

/// <summary>
/// macOS: a launchd daemon that runs as the system's web server user, or with <paramref name="forUser"/> an agent of the
/// current user, whose home folder is <paramref name="root"/>. The folders below either root have the same names.
/// </summary>
internal sealed class LaunchdServiceManager(ICommandRunner runner, string root = "/", bool forUser = false) : IServiceManager
{
    private const string Label = "net.mutate.dashboard";

    // macOS has no simple way to add a service account; _www is its built-in one for web servers.
    private const string User = "_www";

    private string PlistFile => Path.Combine(root, forUser ? "Library/LaunchAgents" : "Library/LaunchDaemons", Label + ".plist");

    private string LogDirectory => Path.Combine(root, "Library/Logs", ServiceCommand.ServiceName);

    public ServicePaths Paths { get; } = new(
        Path.Combine(root, "Library/Application Support", ServiceCommand.ServiceName),
        Path.Combine(root, "Library/Application Support", ServiceCommand.ServiceName, "data"));

    public string? Note => forUser ? "It starts when you sign in, and stops when you sign out." : null;

    // An agent belongs to the desktop session of its user.
    private string Domain => forUser ? $"gui/{runner.Run("id", "-u").Output}" : "system";

    private string Target => $"{Domain}/{Label}";

    public ServiceState GetState()
    {
        if (!File.Exists(PlistFile))
        {
            return ServiceState.NotInstalled;
        }

        (int exitCode, string output) = runner.Run("launchctl", "print", Target);
        return exitCode == 0 && output.Contains("state = running", StringComparison.Ordinal) ? ServiceState.Running : ServiceState.Stopped;
    }

    public void Install(string program)
    {
        Directory.CreateDirectory(LogDirectory);
        if (forUser)
        {
            // The reports hold source code: they are nobody else's business.
            runner.Check("chmod", "700", Paths.SettingsDirectory, LogDirectory);
        }
        else
        {
            runner.Check("chown", $"root:{User}", Paths.SettingsDirectory, Paths.SettingsFile);
            runner.Check("chmod", "750", Paths.SettingsDirectory);
            runner.Check("chmod", "640", Paths.SettingsFile);
            runner.Check("chown", "-R", $"{User}:{User}", Paths.DataDirectory, LogDirectory);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(PlistFile)!);
        File.WriteAllText(PlistFile, PlistText(program));
        // launchd refuses a file that others can write, and a daemon's that is not root's.
        if (!forUser)
        {
            runner.Check("chown", "root:wheel", PlistFile);
        }

        runner.Check("chmod", "644", PlistFile);
        runner.Check("launchctl", "enable", Target);
    }

    public void Uninstall()
    {
        Stop();
        File.Delete(PlistFile);
    }

    // Loading the daemon starts it (RunAtLoad), and launchd reads a changed file only when it is loaded again.
    public void Start()
    {
        Stop();
        runner.Check("launchctl", "bootstrap", Domain, PlistFile);
    }

    // KeepAlive restarts a daemon that is only killed, so stopping is unloading. It is loaded again at the next boot or sign-in.
    public void Stop()
    {
        if (runner.Run("launchctl", "print", Target).ExitCode == 0)
        {
            runner.Check("launchctl", "bootout", Target);
        }
    }

    internal string PlistText(string program)
    {
        string log = Path.Combine(LogDirectory, "dashboard.log");
        var plist = new XElement("plist", new XAttribute("version", "1.0"),
            new XElement("dict",
                Entry("Label", new XElement("string", Label)),
                Entry("ProgramArguments", new XElement("array",
                    new XElement("string", program),
                    new XElement("string", DashboardApp.SettingsOption),
                    new XElement("string", Paths.SettingsFile))),
                forUser ? null : Entry("UserName", new XElement("string", User)),
                Entry("WorkingDirectory", new XElement("string", Paths.DataDirectory)),
                Entry("RunAtLoad", new XElement("true")),
                Entry("KeepAlive", new XElement("true")),
                Entry("StandardOutPath", new XElement("string", log)),
                Entry("StandardErrorPath", new XElement("string", log))));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            {plist}

            """;
    }

    private static object[] Entry(string key, XElement value) => [new XElement("key", key), value];
}
