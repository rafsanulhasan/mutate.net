using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MutateNet.Core;

/// <summary>
/// The processes that a process started, and those that they started, on Windows. <see cref="Process.Kill(bool)"/> looks for them only after
/// it ended the first one. Node.js puts what it starts in a job that ends with it, but not what those processes start. So with Node.js, a
/// shell and a command, the shell is gone by then and nothing leads to the command any more: it would go on, for ever if a mutant made it endless.
/// </summary>
internal static partial class ProcessTree
{
    private const uint SnapProcess = 0x2;
    private const nint InvalidHandle = -1;

    /// <summary>What <paramref name="process"/> started, directly or not. The caller disposes of them.</summary>
    [SupportedOSPlatform("windows")]
    public static List<Process> Below(Process process)
    {
        var parents = new Queue<(int Id, DateTime Started)>();
        try
        {
            parents.Enqueue((process.Id, process.StartTime));
        }
        catch (Win32Exception)
        {
            return []; // Windows does not tell when it started.
        }

        ILookup<int, int> children = Parents().ToLookup(pair => pair.Parent, pair => pair.Id);
        var found = new List<Process>();
        while (parents.TryDequeue(out (int Id, DateTime Started) parent))
        {
            foreach (int id in children[parent.Id])
            {
                // Windows gives numbers of ended processes out again: a child is never older than its parent.
                if (Open(id) is { } child)
                {
                    if (child.Started < parent.Started)
                    {
                        child.Process.Dispose();
                        continue;
                    }

                    found.Add(child.Process);
                    parents.Enqueue((id, child.Started));
                }
            }
        }

        return found;
    }

    private static (Process Process, DateTime Started)? Open(int id)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(id);
            return (process, process.StartTime);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // It has ended, or belongs to the system.
            process?.Dispose();
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static List<(int Id, int Parent)> Parents()
    {
        var found = new List<(int, int)>();
        nint snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == InvalidHandle)
        {
            return found;
        }

        try
        {
            var entry = new ProcessEntry { Size = (uint)Unsafe.SizeOf<ProcessEntry>() };
            for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
            {
                found.Add(((int)entry.ProcessId, (int)entry.ParentProcessId));
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return found;
    }

    /// <summary>PROCESSENTRY32W.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        public FileName ExeFile;
    }

    /// <summary>MAX_PATH characters.</summary>
    [InlineArray(260)]
    private struct FileName
    {
        private ushort _first;
    }

    [LibraryImport("kernel32")]
    private static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint snapshot, ref ProcessEntry entry);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
