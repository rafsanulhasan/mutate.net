namespace MutateNet.Dashboard;

/// <summary>Linux: a hardened systemd unit that runs as its own system user.</summary>
internal sealed class SystemdServiceManager(ICommandRunner runner, string root = "/") : IServiceManager
{
    private const string User = ServiceCommand.ServiceName;
    private const string Unit = ServiceCommand.ServiceName + ".service";

    private string UnitFile => Path.Combine(root, "etc/systemd/system", Unit);

    public ServicePaths Paths { get; } = new(
        Path.Combine(root, "etc", ServiceCommand.ServiceName),
        Path.Combine(root, "var/lib", ServiceCommand.ServiceName));

    public ServiceState GetState() =>
        !File.Exists(UnitFile) ? ServiceState.NotInstalled
        : runner.Run("systemctl", "is-active", "--quiet", Unit).ExitCode == 0 ? ServiceState.Running
        : ServiceState.Stopped;

    public void Install(string program)
    {
        if (runner.Run("id", "-u", User).ExitCode != 0)
        {
            runner.Check("useradd", "--system", "--user-group", "--no-create-home", "--home-dir", Paths.DataDirectory, "--shell", "/usr/sbin/nologin", User);
        }

        // The settings can hold keys: root writes them, the service reads them, nobody else does.
        runner.Check("chown", "-R", $"root:{User}", Paths.SettingsDirectory);
        runner.Check("chmod", "750", Paths.SettingsDirectory);
        runner.Check("chmod", "640", Paths.SettingsFile);
        runner.Check("chown", "-R", $"{User}:{User}", Paths.DataDirectory);
        runner.Check("chmod", "750", Paths.DataDirectory);

        Directory.CreateDirectory(Path.GetDirectoryName(UnitFile)!);
        File.WriteAllText(UnitFile, UnitText(program));
        runner.Check("systemctl", "daemon-reload");
        runner.Check("systemctl", "enable", "--quiet", Unit);
    }

    public void Uninstall()
    {
        runner.Check("systemctl", "disable", "--now", "--quiet", Unit);
        File.Delete(UnitFile);
        runner.Check("systemctl", "daemon-reload");
    }

    // The unit is Type=notify, so the restart returns once the dashboard listens, or fails.
    public void Start()
    {
        // Forgets earlier starts: systemd refuses the sixth within ten seconds, which is meant for a crash loop.
        runner.Run("systemctl", "reset-failed", Unit);
        runner.Check("systemctl", "restart", Unit);
    }

    public void Stop() => runner.Check("systemctl", "stop", Unit);

    internal string UnitText(string program) => $"""
        # Written by 'mutate-dashboard service install', which replaces it; change it with 'systemctl edit {ServiceCommand.ServiceName}'.
        [Unit]
        Description=mutate.net dashboard
        Documentation=https://github.com/rafsanulhasan/mutate.net/blob/main/docs/dashboard.md
        After=network-online.target
        Wants=network-online.target

        [Service]
        Type=notify
        ExecStart={Quote(program)} {DashboardApp.SettingsOption} {Quote(Paths.SettingsFile)}
        User={User}
        Group={User}
        WorkingDirectory={Paths.DataDirectory}
        Restart=on-failure
        RestartSec=5
        UMask=0027
        NoNewPrivileges=yes
        ProtectSystem=strict
        ReadWritePaths={Paths.DataDirectory}
        ProtectHome=read-only
        PrivateTmp=yes
        PrivateDevices=yes
        ProtectKernelTunables=yes
        ProtectKernelModules=yes
        ProtectControlGroups=yes
        RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX AF_NETLINK
        RestrictSUIDSGID=yes
        LockPersonality=yes

        [Install]
        WantedBy=multi-user.target

        """;

    // systemd expands % and $ in ExecStart, also inside quotes.
    private static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal).Replace("$", "$$", StringComparison.Ordinal) + "\"";
}
