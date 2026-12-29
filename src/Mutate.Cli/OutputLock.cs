namespace MutateNet.Cli;

/// <summary>
/// Keeps a second run out of the output folder of a run that goes on: both would write the same assemblies, reports and
/// verdicts. The system gives the lock back when the process ends, however it ends.
/// </summary>
internal sealed class OutputLock : IDisposable
{
    /// <summary>The name of the file in the output folder that stands for the lock.</summary>
    internal const string FileName = "run.lock";

    private const int SharingViolation = 32;
    private const int LockViolation = 33;

    private readonly FileStream _file;

    private OutputLock(FileStream file, string directory)
    {
        _file = file;
        Directory = directory;
    }

    /// <summary>The folder it is for.</summary>
    public string Directory { get; }

    /// <summary>What to tell when <see cref="TryTake"/> gives nothing.</summary>
    public static string InUse(string directory) =>
        $"Another mutate.net run is using {directory}. Wait until it ends, or give this run a folder of its own with --output.";

    /// <summary>Takes the lock of a folder, which is made when it is not there; null when another run has it.</summary>
    public static OutputLock? TryTake(string directory)
    {
        System.IO.Directory.CreateDirectory(directory);
        try
        {
            return new OutputLock(new FileStream(Path.Combine(directory, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose), directory);
        }
        catch (IOException ex) when (IsTaken(ex, OperatingSystem.IsWindows()))
        {
            return null;
        }
    }

    /// <summary>Tells a file another process has open from a full disk and the like.</summary>
    internal static bool IsTaken(IOException exception, bool windows) =>
        exception.GetType() == typeof(IOException) && (windows
            ? (exception.HResult & 0xFFFF) is SharingViolation or LockViolation
            : exception.HResult is 11 or 35); // EWOULDBLOCK on Linux and on macOS

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();
}
