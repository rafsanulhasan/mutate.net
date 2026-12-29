using System.Runtime.InteropServices;

namespace MutateNet.Cli;

/// <summary>
/// Turns what asks a program to stop into a cancelled token, so that a run ends in order: Ctrl+C, Ctrl+Break on Windows
/// (Ctrl+\ elsewhere, SIGQUIT), the stop signal that CI servers, containers and <c>kill</c> send (SIGTERM), and a terminal
/// that is closed (SIGHUP). Asked a second time, the process ends at once.
/// </summary>
public sealed class StopSignals : IDisposable
{
    /// <summary>
    /// Two signals so close together are one request: a shell and the <c>dotnet</c> command that started the tool may both pass it on.
    /// </summary>
    internal static readonly TimeSpan Together = TimeSpan.FromSeconds(1);

    /// <summary>Windows ends a program this long after its window was closed, whatever it does.</summary>
    private static readonly TimeSpan s_windowsLimit = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly ManualResetEventSlim _ended = new();
    private readonly TimeProvider _time;
    private readonly List<PosixSignalRegistration> _registrations = [];
    private readonly Lock _lock = new();
    private long? _first;

    /// <summary>Listens until it is disposed.</summary>
    public StopSignals()
        : this(TimeProvider.System)
    {
        foreach (PosixSignal signal in (PosixSignal[])[PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGTERM, PosixSignal.SIGHUP])
        {
            _registrations.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = Request();
                if (OperatingSystem.IsWindows() && context.Signal is PosixSignal.SIGTERM or PosixSignal.SIGHUP)
                {
                    // Windows ends the process as soon as this returns, unlike after Ctrl+C and Ctrl+Break.
                    _ended.Wait(s_windowsLimit);
                }
            }));
        }
    }

    internal StopSignals(TimeProvider time) => _time = time;

    /// <summary>Cancelled by the first request.</summary>
    public CancellationToken Token => _stop.Token;

    /// <summary>Takes a request to stop. False when it is a second one, which the system should carry out itself.</summary>
    internal bool Request()
    {
        lock (_lock)
        {
            if (_first is { } first)
            {
                return _time.GetElapsedTime(first) < Together;
            }

            _first = _time.GetTimestamp();
        }

        // Not on this thread: what waits for the token would run in the signal's handler.
        _ = _stop.CancelAsync();
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _ended.Set();
        foreach (PosixSignalRegistration registration in _registrations)
        {
            registration.Dispose();
        }
    }
}
