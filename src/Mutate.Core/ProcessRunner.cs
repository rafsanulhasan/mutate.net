using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MutateNet.Core;

/// <summary>The outcome of a finished (or stopped) process.</summary>
/// <param name="ExitCode">The exit code; -1 when the process was stopped.</param>
/// <param name="Output">Standard output.</param>
/// <param name="Error">Standard error.</param>
/// <param name="TimedOut">True when the process ran past its limit and was stopped.</param>
/// <param name="Elapsed">How long it ran.</param>
public sealed record ProcessResult(int ExitCode, string Output, string Error, bool TimedOut, TimeSpan Elapsed);

/// <summary>Runs a process to completion with redirected streams, a time limit and extra environment variables.</summary>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        await OffContext.Leave();
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach ((string name, string? value) in environment)
            {
                info.Environment[name] = value; // null leaves the variable out
            }
        }

        long start = Stopwatch.GetTimestamp();
        Process process;
        try
        {
            process = Process.Start(info)!; // null only for a document the shell opens
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Could not start {fileName}: {ex.Message}", ex);
        }

        using (process)
        {
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout is { } t)
            {
                CpuLimit.Set(process.Id, t);
                limit.CancelAfter(t);
            }

            bool timedOut = false;
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                Stop(process);
                cancellationToken.ThrowIfCancellationRequested();
                timedOut = true;
            }

            string stdout = await output;
            string stderr = await error;
            return new ProcessResult(timedOut ? -1 : process.ExitCode, stdout, stderr, timedOut, Stopwatch.GetElapsedTime(start));
        }
    }

    /// <summary>Kills a process and everything it started; nothing happens when it has exited or was disposed of already.</summary>
    public static void Stop(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        List<Process> below = [];
        try
        {
            if (OperatingSystem.IsWindows())
            {
                below = ProcessTree.Below(process);
            }

            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // There is no process any more.
        }

        foreach (Process child in below)
        {
            using (child)
            {
                try
                {
                    child.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // It ended with the others.
                }
            }
        }
    }
}
