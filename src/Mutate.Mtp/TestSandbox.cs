using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MutateNet.Mtp;

/// <summary>A copy of a test project's output with the mutated assembly in place of the original.</summary>
/// <remarks>
/// Test outputs run to hundreds of megabytes, nearly all of it assemblies and native libraries that never change, so
/// those are hard-linked to the originals where the file system allows it and cost no disk space. Every other file
/// is copied, so a test that writes to a file of its output (a settings file, a database) never writes through to
/// the original. The mutated assembly and its .pdb are always fresh copies.
/// <para>
/// Tests read files by a path from their output folder, such as <c>../../../TestFiles</c> of the project. So the copy of
/// an output under <c>bin</c> goes beside it, equally deep: <c>bin/Release/net10.0</c> to <c>bin/mutate-1a2b3c4d5e6f/net10.0</c>. The
/// working directory then holds a file that names the copy, and deleting the working directory deletes the copy too.
/// </para>
/// </remarks>
public static partial class TestSandbox
{
    private const string Everything = "*";

    // Files a test never writes to: linking them is safe and is where the space goes.
    private static readonly HashSet<string> LinkableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".exe", ".pdb", ".so", ".dylib", ".a",
    };

    /// <summary>The name of the sandbox folder under the working directory, for an output that is not under <c>bin</c>.</summary>
    public const string DirectoryName = "sandbox";

    /// <summary>The file in the working directory that names a sandbox beside the test output.</summary>
    internal const string PointerName = "sandbox.path";

    /// <summary>
    /// Copies the directory of <paramref name="testApplicationPath"/> to a folder beside it, or, for one that is not under
    /// <c>bin</c>, to <c>sandbox/</c> under <paramref name="workingDirectory"/> (replacing an earlier copy), then puts the mutated assembly in place of the
    /// file with its name, and its .pdb when the mutated one exists. Returns the test application's path in the copy.
    /// </summary>
    public static string Create(string testApplicationPath, string mutatedAssemblyPath, string workingDirectory) =>
        Create(testApplicationPath, [mutatedAssemblyPath], workingDirectory, out _);

    /// <summary>
    /// As <see cref="Create(string, string, string)"/>, and says how the files got there: how many were hard-linked
    /// and how many bytes were copied.
    /// </summary>
    public static string Create(string testApplicationPath, string mutatedAssemblyPath, string workingDirectory, out SandboxStats stats) =>
        Create(testApplicationPath, [mutatedAssemblyPath], workingDirectory, out stats);

    /// <summary>
    /// Like <see cref="Create(string, string, string, out SandboxStats)"/> with several mutated assemblies (one per
    /// project of a solution): each one that the test output holds replaces the original; the others are skipped.
    /// At least one must be there.
    /// </summary>
    public static string Create(string testApplicationPath, IReadOnlyList<string> mutatedAssemblyPaths, string workingDirectory, out SandboxStats stats) =>
        Create(testApplicationPath, mutatedAssemblyPaths, workingDirectory, (link, existing) => TryCreateHardLink(link, existing, OperatingSystem.IsWindows()), out stats);

    /// <summary>With <paramref name="link"/>, which makes the first path a hard link to the second or returns false.</summary>
    internal static string Create(string testApplicationPath, IReadOnlyList<string> mutatedAssemblyPaths, string workingDirectory, Func<string, string, bool> link, out SandboxStats stats)
    {
        ArgumentNullException.ThrowIfNull(mutatedAssemblyPaths);
        string source = Path.GetDirectoryName(Path.GetFullPath(testApplicationPath))
            ?? throw new ArgumentException("The test application path has no directory.", nameof(testApplicationPath));
        string[] present = [.. mutatedAssemblyPaths.Where(m => File.Exists(Path.Combine(source, Path.GetFileName(m))))];
        if (present.Length == 0)
        {
            string names = string.Join(", ", mutatedAssemblyPaths.Select(Path.GetFileName));
            throw new InvalidOperationException(
                $"{names} is not in the test output {source}. Does the test project reference the project being mutated?");
        }

        string target = Prepare(source, Path.GetFullPath(workingDirectory));
        string[] originals = [.. present.Select(m => Path.Combine(target, Path.GetFileName(m)))];
        var counter = new Counter();
        CopyDirectory(source, target, skip: [.. originals, .. originals.Select(o => Path.ChangeExtension(o, ".pdb"))], link, counter);

        // Plain copies, never links: these are the only files that differ from the original output. Without a
        // mutated .pdb the original one is left out, since it would not match.
        for (int i = 0; i < present.Length; i++)
        {
            File.Copy(present[i], originals[i]);
            counter.CopiedBytes += new FileInfo(originals[i]).Length;
            string mutatedPdb = Path.ChangeExtension(present[i], ".pdb");
            if (File.Exists(mutatedPdb))
            {
                string originalPdb = Path.ChangeExtension(originals[i], ".pdb");
                File.Copy(mutatedPdb, originalPdb);
                counter.CopiedBytes += new FileInfo(originalPdb).Length;
            }
        }

        stats = new SandboxStats(counter.Linked, counter.Copied, counter.LinkedBytes, counter.CopiedBytes);
        return Path.Combine(target, Path.GetFileName(testApplicationPath));
    }

    /// <summary>
    /// Deletes <paramref name="directory"/> and everything in it, if it exists. Retries briefly, since a test host
    /// that just exited can still hold its files open for a moment on Windows. Returns false when some of it is left.
    /// </summary>
    public static bool TryDeleteDirectory(string directory) => TryDeleteDirectory(directory, DeleteDirectory, Thread.Sleep);

    internal static bool TryDeleteDirectory(string directory, Action<string> delete, Action<int> sleep)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                delete(directory);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 4)
                {
                    return false;
                }

                sleep(100 * (attempt + 1));
            }
        }
    }

    /// <summary>The folder for the copy of <paramref name="source"/>, without what an earlier run left there.</summary>
    private static string Prepare(string source, string workingDirectory)
    {
        string inside = Path.Combine(workingDirectory, DirectoryName);
        DeleteDirectory(inside);
        if (Beside(source, workingDirectory) is not { } beside)
        {
            return inside;
        }

        try
        {
            DeleteDirectory(beside.Folder);
            // The pointer first: a run that ends right here leaves nothing that the next one doesn't find.
            Directory.CreateDirectory(workingDirectory);
            File.WriteAllText(Path.Combine(workingDirectory, PointerName), beside.Folder);
            Directory.CreateDirectory(beside.Target);
            return beside.Target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The build output can be read-only.
            return inside;
        }
    }

    /// <summary>
    /// Where the copy of a build output goes so that <c>..</c> leads to the same folders as from the output itself, and the
    /// folder to delete afterwards. Null when the output is not under a <c>bin</c> folder, where a folder more could be in the way.
    /// </summary>
    internal static (string Folder, string Target)? Beside(string source, string workingDirectory)
    {
        source = Path.TrimEndingDirectorySeparator(source);
        if (Path.GetDirectoryName(source) is not { } parent)
        {
            return null;
        }

        string name = NameFor(workingDirectory);
        if (Path.GetDirectoryName(parent) is { } above && InBin(above))
        {
            string folder = Path.Combine(above, name);
            return (folder, Path.Combine(folder, Path.GetFileName(source)));
        }

        string sibling = Path.Combine(parent, name);
        return InBin(parent) ? (sibling, sibling) : null;
    }

    /// <summary>Whether <paramref name="directory"/> is <c>bin</c> or up to two levels below it (<c>bin/x64/Release</c>).</summary>
    private static bool InBin(string directory)
    {
        string? folder = directory;
        for (int level = 0; level < 3 && folder is not null; level++, folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetFileName(folder).Equals("bin", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One name per working directory: runs side by side don't meet, and the next run in the same place replaces what a killed one left.</summary>
    private static string NameFor(string workingDirectory) =>
        "mutate-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingDirectory)))))[..12];

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            foreach (string pointer in Directory.EnumerateFiles(directory, PointerName, SearchOption.AllDirectories))
            {
                string sandbox = File.ReadAllText(pointer);
                // Only a folder that this class made for this working directory, whatever the file says.
                if (Path.GetFileName(sandbox) == NameFor(Path.GetDirectoryName(pointer)!) && Directory.Exists(sandbox))
                {
                    Directory.Delete(Writable(sandbox), recursive: true);
                }
            }

            Directory.Delete(Writable(directory), recursive: true);
        }
    }

    /// <summary>Read-only files (copied from a read-only output, never linked) would stop the delete on Windows: makes them writable.</summary>
    internal static string Writable(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, Everything, SearchOption.AllDirectories))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }

        return directory;
    }

    private static void CopyDirectory(string source, string target, string[] skip, Func<string, string, bool> link, Counter counter)
    {
        Directory.CreateDirectory(target);
        foreach (string directory in Directory.EnumerateDirectories(source, Everything, SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        bool canLink = true;
        foreach (string file in Directory.EnumerateFiles(source, Everything, SearchOption.AllDirectories))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            if (skip.Contains(destination, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            long length = new FileInfo(file).Length;
            // A read-only file is copied: the delete clears the flag, and on a link that would clear it on the original.
            if (canLink && LinkableExtensions.Contains(Path.GetExtension(file)) && (File.GetAttributes(file) & FileAttributes.ReadOnly) == 0)
            {
                if (link(destination, file))
                {
                    counter.Linked++;
                    counter.LinkedBytes += length;
                    continue;
                }

                // Another volume, or a file system without hard links: the rest won't link either.
                canLink = false;
            }

            File.Copy(file, destination);
            counter.Copied++;
            counter.CopiedBytes += length;
        }
    }

    internal static bool TryCreateHardLink(string link, string existing, bool windows)
    {
        try
        {
            return windows
                ? CreateHardLinkW(link, existing, IntPtr.Zero)
                : LinkUnix(existing, link) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("kernel32", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int LinkUnix(string existing, string link);

    private sealed class Counter
    {
        public int Linked;
        public int Copied;
        public long LinkedBytes;
        public long CopiedBytes;
    }
}

/// <summary>How a sandbox was filled: files hard-linked to the original output, and files copied.</summary>
public readonly record struct SandboxStats(int LinkedFiles, int CopiedFiles, long LinkedBytes, long CopiedBytes);
