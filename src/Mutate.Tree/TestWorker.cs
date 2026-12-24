using System.Diagnostics;
using System.Text;
using MutateNet.Core;

namespace MutateNet.Tree;

/// <summary>
/// A test process that stays up and answers requests: one line on its standard input, one line that starts with
/// <c>@@mutate </c> on its standard output. Everything else it writes is kept as its log.
/// </summary>
public sealed class TestWorker
{
    private const string Mark = "@@mutate ";
    private readonly OutputTail _log = new();
    private readonly Process _process;
    private readonly Task _errors;

    private TestWorker(Process process)
    {
        _process = process;
        _errors = ReadErrorsAsync();
    }

    /// <summary>The last lines it wrote, besides its answers.</summary>
    public string Log => _log.ToString();

    /// <summary>Starts a process; an environment variable with a null value is left out.</summary>
    public static TestWorker Start(string program, IEnumerable<string> arguments, string directory, IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var info = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach ((string name, string? value) in environment)
        {
            info.Environment[name] = value;
        }

        try
        {
            return new TestWorker(Process.Start(info)!);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new TreeRunFailedException($"Could not start {program}: {ex.Message}");
        }
    }

    /// <summary>Sends a request; false when the process has ended.</summary>
    public async Task<bool> SendAsync(string request, CancellationToken cancellationToken)
    {
        try
        {
            await _process.StandardInput.WriteLineAsync(request.AsMemory(), cancellationToken).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>The next answer, without its mark; null when the process has ended.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        while (await _process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            // Tests can leave a line unfinished in front of it.
            int mark = line.IndexOf(Mark, StringComparison.Ordinal);
            if (mark >= 0)
            {
                return line[(mark + Mark.Length)..];
            }

            _log.Add(line);
        }

        return null;
    }

    /// <summary>Kills the process with everything it started, and waits for the rest of its log.</summary>
    public async Task StopAsync()
    {
        Kill();
        await _errors.ConfigureAwait(false);
        await _process.WaitForExitAsync().ConfigureAwait(false);
        _process.Dispose();
    }

    private void Kill()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    private async Task ReadErrorsAsync()
    {
        while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            _log.Add(line);
        }
    }
}
