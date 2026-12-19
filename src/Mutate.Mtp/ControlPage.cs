using System.IO.MemoryMappedFiles;

namespace MutateNet.Mtp;

/// <summary>
/// The runner's side of the control file a mutated assembly maps when <c>MUTATE_CONTROL_FILE</c> names it.
/// One page per test host: the runner sets the active mutant and reads hits between test runs, and the host
/// never restarts. The layout matches <c>MutateNet.Runtime.MutantControl</c>: magic, active id, capture flag,
/// mutant count (4 bytes each, little-endian on every platform .NET runs on), then one byte per mutant id.
/// </summary>
public sealed class ControlPage : IDisposable
{
    /// <summary>The environment variable the runtime reads the control file path from.</summary>
    public const string EnvironmentVariable = "MUTATE_CONTROL_FILE";

    internal const int Magic = 0x4D555431;
    internal const int HeaderSize = 16;
    private const int ActiveOffset = 4;
    private const int CaptureOffset = 8;
    private const int CountOffset = 12;

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly int _mutantCount;

    private ControlPage(string path, MemoryMappedFile file, MemoryMappedViewAccessor view, int mutantCount)
    {
        Path = path;
        _file = file;
        _view = view;
        _mutantCount = mutantCount;
    }

    /// <summary>The control file's path, to pass to the test host in <see cref="EnvironmentVariable"/>.</summary>
    public string Path { get; }

    /// <summary>Creates (or overwrites) a control file sized for <paramref name="mutantCount"/> mutants, with no mutant active.</summary>
    public static ControlPage Create(string path, int mutantCount)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegative(mutantCount);
        long size = HeaderSize + (long)mutantCount + 1;
        // The test host maps the same file, so share it both ways.
        var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        stream.SetLength(size);
        MemoryMappedFile file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
        MemoryMappedViewAccessor view = file.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);
        view.Write(CountOffset, mutantCount);
        view.Write(ActiveOffset, 0);
        view.Write(CaptureOffset, 0);
        view.Flush();
        // The magic goes last: the runtime rejects a page until it is set.
        Interlocked.MemoryBarrier();
        view.Write(0, Magic);
        view.Flush();
        return new ControlPage(path, file, view, mutantCount);
    }

    /// <summary>The active mutant id (0 = none).</summary>
    public int ActiveMutant
    {
        get => _view.ReadInt32(ActiveOffset);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, _mutantCount);
            _view.Write(ActiveOffset, value);
            Interlocked.MemoryBarrier();
        }
    }

    /// <summary>Clears the hits and starts recording which mutants the code under test reaches.</summary>
    public void StartCoverage()
    {
        for (long i = 0; i <= _mutantCount; i++)
        {
            _view.Write(HeaderSize + i, (byte)0);
        }

        Interlocked.MemoryBarrier();
        _view.Write(CaptureOffset, 1);
        Interlocked.MemoryBarrier();
    }

    /// <summary>Stops recording and returns the ids of the mutants reached since <see cref="StartCoverage"/>, ascending.</summary>
    public int[] StopCoverage()
    {
        _view.Write(CaptureOffset, 0);
        Interlocked.MemoryBarrier();
        return ReadHits();
    }

    /// <summary>The ids of the mutants recorded so far, ascending, without stopping the capture.</summary>
    public int[] ReadHits()
    {
        var hits = new byte[_mutantCount + 1];
        _view.ReadArray(HeaderSize, hits, 0, hits.Length);
        var result = new List<int>();
        for (int i = 1; i < hits.Length; i++)
        {
            if (hits[i] != 0)
            {
                result.Add(i);
            }
        }

        return [.. result];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }
}
