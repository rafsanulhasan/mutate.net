namespace MutateNet.Dashboard;

/// <summary>
/// Linux: a hardened systemd unit that runs as its own system user, or with <paramref name="home"/> a unit of the current
/// user's own systemd.
/// </summary>
internal sealed class SystemdServiceManager(ICommandRunner runner, string root = "/", UserFolders? home = null) : IServiceManager
{
    private const string User = ServiceCommand.ServiceName;
    private const string Unit = ServiceCommand.ServiceName + ".service";

    private string UnitFile => home is null ? Path.Combine(root, "etc/systemd/system", Unit) : Path.Combine(home.Settings, "systemd/user", Unit);

    public ServicePaths Paths { get; } = new(
        Path.Combine(home?.Settings ?? Path.Combine(root, "etc"), ServiceCommand.ServiceName),
        Path.Combine(home?.Data ?? Path.Combine(root, "var/lib"), ServiceCommand.ServiceName));

    public string? Note => home is null ? null : "It runs while you are signed in. To start it with the machine and keep it running after you sign out: loginctl enable-linger";

    public ServiceState GetState() =>
        !File.Exists(UnitFile) ? ServiceState.NotInstalled
        : runner.Run("systemctl", Scoped("is-active", "--quiet", Unit)).ExitCode == 0 ? ServiceState.Running
        : ServiceState.Stopped;

    public void Install(string program)
    {
        if (home is null)
        {
            MakeUser();
        }
        else
        {
            // The reports hold source code: they are nobody else's business.
            runner.Check("chmod", "700", Paths.SettingsDirectory, Paths.DataDirectory);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(UnitFile)!);
        File.WriteAllText(UnitFile, UnitText(program));
        Systemctl("daemon-reload");
        Systemctl("enable", "--quiet", Unit);
    }

    private void MakeUser()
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
    }

    public void Uninstall()
    {
        Systemctl("disable", "--now", "--quiet", Unit);
        File.Delete(UnitFile);
        Systemctl("daemon-reload");
    }

    // The unit is Type=notify, so the restart returns once the dashboard listens, or fails.
    public void Start()
    {
        // Forgets earlier starts: systemd refuses the sixth within ten seconds, which is meant for a crash loop.
        runner.Run("systemctl", Scoped("reset-failed", Unit));
        Systemctl("restart", Unit);
    }

    public void Stop() => Systemctl("stop", Unit);

    private void Systemctl(params string[] args) => runner.Check("systemctl", Scoped(args));

    private string[] Scoped(params string[] args) => home is null ? args : ["--user", .. args];

    internal string UnitText(string program) => home is null ? MachineUnit(program) : UserUnit(program);

    // Without the machine unit's sandbox: a user's systemd needs user namespaces for it, which Ubuntu turns off.
    private string UserUnit(string program) => $"""
        # Written by 'mutate-dashboard service install --user', which replaces it; change it with 'systemctl --user edit {ServiceCommand.ServiceName}'.
        [Unit]
        Description=mutate.net dashboard
        Documentation=https://github.com/rafsanulhasan/mutate.net/blob/main/docs/dashboard.md

        [Service]
        Type=notify
        ExecStart={Quote(program)} {DashboardApp.SettingsOption} {Quote(Paths.SettingsFile)}
        WorkingDirectory={Paths.DataDirectory.Replace("%", "%%", StringComparison.Ordinal)}
        Restart=on-failure
        RestartSec=5
        UMask=0077
        NoNewPrivileges=yes

        [Install]
        WantedBy=default.target

        """;

    private string MachineUnit(string program) => $"""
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
