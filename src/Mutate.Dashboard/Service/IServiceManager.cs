using System.ComponentModel;
using System.Diagnostics;

namespace MutateNet.Dashboard;

internal enum ServiceState
{
    NotInstalled,
    Stopped,
    Running,
}

/// <summary>One operating system's service manager.</summary>
internal interface IServiceManager
{
    ServicePaths Paths { get; }

    /// <summary>What the user should know about when the installed service runs; null when it simply runs with the machine.</summary>
    string? Note => null;

    ServiceState GetState();

    /// <summary>Registers <paramref name="program"/>, or updates the registration. The settings file exists already.</summary>
    void Install(string program);

    /// <summary>Stops and removes the service. Settings and data stay.</summary>
    void Uninstall();

    void Start();

    void Stop();
}

/// <summary>Where a service keeps its files: outside the program's folder, which an upgrade replaces.</summary>
internal sealed record ServicePaths(string SettingsDirectory, string DataDirectory)
{
    public string SettingsFile => Path.Combine(SettingsDirectory, "settings.json");

    public string Database => Path.Combine(DataDirectory, "dashboard.db");
}

/// <summary>The service manager refused, with a message for the user.</summary>
internal sealed class ServiceException : Exception
{
    public ServiceException()
    {
    }

    public ServiceException(string message)
        : base(message)
    {
    }

    public ServiceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Runs the system's service tools; tests record the calls instead.</summary>
internal interface ICommandRunner
{
    /// <summary>Runs a command and returns its exit code and output.</summary>
    (int ExitCode, string Output) Run(string file, params string[] args);
}

internal sealed class CommandRunner : ICommandRunner
{
    public (int ExitCode, string Output) Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        try
        {
            // Only a file that the shell opens can start without a process of its own.
            using Process process = Process.Start(info)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, (output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult()).Trim());
        }
        catch (Win32Exception ex)
        {
            throw new ServiceException($"{file} could not be run: {ex.Message}", ex);
        }
    }
}

internal static class CommandRunnerExtensions
{
    /// <summary>Runs a command that must succeed.</summary>
    public static void Check(this ICommandRunner runner, string file, params string[] args)
    {
        (int exitCode, string output) = runner.Run(file, args);
        if (exitCode != 0)
        {
            throw new ServiceException($"'{file} {string.Join(' ', args)}' failed with exit code {exitCode}. {output}".TrimEnd());
        }
    }
}
