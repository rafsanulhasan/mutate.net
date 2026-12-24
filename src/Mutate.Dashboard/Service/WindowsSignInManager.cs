using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Win32;

namespace MutateNet.Dashboard;

/// <summary>
/// Windows without an administrator: only they can register a service, so the dashboard starts when the user signs in,
/// from the registry's <c>Run</c> key, as a program without a window.
/// </summary>
internal sealed class WindowsSignInManager(WindowsSession session, string localAppData) : IServiceManager
{
    /// <summary>The dashboard as a program without a console, next to the one with it.</summary>
    public const string Program = ServiceCommand.ServiceName + "w";

    public ServicePaths Paths { get; } = new(
        Path.Combine(localAppData, ServiceCommand.ServiceName),
        Path.Combine(localAppData, ServiceCommand.ServiceName, "data"));

    public string? Note => "It starts when you sign in, and stops when you sign out.";

    // How long a started dashboard must stay up: a port in use shows only once it listens.
    internal TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(3);

    // Tests put a clock of their own here.
    internal Action<TimeSpan> Sleep { get; init; } = Thread.Sleep;

    private string LogFile => Path.Combine(Paths.SettingsDirectory, "dashboard.log");

    public ServiceState GetState() =>
        session.ReadCommand() is null ? ServiceState.NotInstalled
        : session.IsRunning() ? ServiceState.Running
        : ServiceState.Stopped;

    public void Install(string program)
    {
        string windowless = Path.Combine(Path.GetDirectoryName(program)!, Program + ".exe");
        if (!File.Exists(windowless))
        {
            throw new ServiceException($"{windowless} is missing: extract the whole archive, or install the dashboard again.");
        }

        session.WriteCommand($"\"{windowless}\" {DashboardApp.SettingsOption} \"{Paths.SettingsFile}\" {DashboardProgram.LogFileOption} \"{LogFile}\"");
    }

    public void Uninstall()
    {
        Stop();
        session.WriteCommand(null);
    }

    public void Start()
    {
        Stop();

        // Install wrote it: "program" arguments.
        string[] command = session.ReadCommand()!.Split('"', 3);
        session.Start(command[1], command[2].TrimStart());
        Sleep(SettleTime);
        if (!session.IsRunning())
        {
            throw new ServiceException($"The dashboard did not start. Look in {LogFile}.");
        }
    }

    public void Stop() => session.Stop();
}

/// <summary>What the dashboard needs of the signed-in user's Windows session.</summary>
/// <param name="ReadCommand">The command that runs at sign-in, or null.</param>
/// <param name="WriteCommand">Sets that command, or removes it with null.</param>
/// <param name="IsRunning">Whether the dashboard without a console runs in this session.</param>
/// <param name="Start">Starts a program with its arguments.</param>
/// <param name="Stop">Ends the dashboard without a console, if it runs.</param>
internal sealed record WindowsSession(Func<string?> ReadCommand, Action<string?> WriteCommand, Func<bool> IsRunning, Action<string, string> Start, Action Stop)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>The session of the user who runs this program.</summary>
    [SuppressMessage("Interoperability", "CA1416", Justification = "Only called by the Windows sign-in manager.")]
    public static WindowsSession Current => new(
        () =>
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ServiceCommand.ServiceName) as string;
        },
        command =>
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (command is null)
            {
                key.DeleteValue(ServiceCommand.ServiceName, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(ServiceCommand.ServiceName, command);
            }
        },
        () => WithProcesses(WindowsSignInManager.Program, processes => processes.Count > 0),
        StartProgram,
        () => WithProcesses(WindowsSignInManager.Program, processes =>
        {
            // It has no window or console to ask, and SQLite keeps its file whole when a process ends.
            processes.ForEach(End);
            return true;
        }));

    // Through the shell: the program then does not hold on to the output of an installer that waits for this one.
    internal static void StartProgram(string program, string arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program)! })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            throw new ServiceException($"{program} could not be started: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Calls <paramref name="use"/> with the programs of a name in this session: other users can have theirs. This process is not among them: an
    /// installer runs the service commands with the program without a console, too.
    /// </summary>
    internal static bool WithProcesses(string name, Func<List<Process>, bool> use)
    {
        using var self = Process.GetCurrentProcess();
        Process[] all = Process.GetProcessesByName(name);
        try
        {
            return use([.. all.Where(p => p.Id != self.Id && p.SessionId == self.SessionId)]);
        }
        finally
        {
            Array.ForEach(all, p => p.Dispose());
        }
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit();
        }
        catch (Win32Exception ex)
        {
            throw new ServiceException($"The dashboard did not stop: {ex.Message}", ex);
        }
    }
}
