using System.Runtime.InteropServices;

namespace MutateNet.Mtp;

/// <summary>A copy of a test project's output with the mutated assembly in place of the original.</summary>
/// <remarks>
/// Test outputs run to hundreds of megabytes, nearly all of it assemblies and native libraries that never change, so
/// those are hard-linked to the originals where the file system allows it and cost no disk space. Every other file
/// is copied, so a test that writes to a file of its output (a settings file, a database) never writes through to
/// the original. The mutated assembly and its .pdb are always fresh copies.
/// </remarks>
public static partial class TestSandbox
{
    // Files a test never writes to: linking them is safe and is where the space goes.
    private static readonly HashSet<string> LinkableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".exe", ".pdb", ".so", ".dylib", ".a",
    };

    /// <summary>The name of the sandbox folder under the working directory.</summary>
    public const string DirectoryName = "sandbox";

    /// <summary>
    /// Copies the directory of <paramref name="testApplicationPath"/> to <c>sandbox/</c> under
    /// <paramref name="workingDirectory"/> (replacing an earlier copy), then puts the mutated assembly in place of the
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
    public static string Create(string testApplicationPath, IReadOnlyList<string> mutatedAssemblyPaths, string workingDirectory, out SandboxStats stats)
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

        string target = Path.Combine(Path.GetFullPath(workingDirectory), DirectoryName);
        DeleteDirectory(target);
        string[] originals = [.. present.Select(m => Path.Combine(target, Path.GetFileName(m)))];
        var counter = new Counter();
        CopyDirectory(source, target, skip: [.. originals, .. originals.Select(o => Path.ChangeExtension(o, ".pdb"))], counter);

        // Plain copies, never links: these are the only files that differ from the original output. Without a
        // mutated .pdb the original one is left out, since it would not match.
        for (int i = 0; i < present.Length; i++)
        {
            File.Copy(present[i], originals[i], overwrite: false);
            counter.CopiedBytes += new FileInfo(originals[i]).Length;
            string mutatedPdb = Path.ChangeExtension(present[i], ".pdb");
            if (File.Exists(mutatedPdb))
            {
                string originalPdb = Path.ChangeExtension(originals[i], ".pdb");
                File.Copy(mutatedPdb, originalPdb, overwrite: false);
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
    public static bool TryDeleteDirectory(string directory)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                DeleteDirectory(directory);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 4)
                {
                    return false;
                }

                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    private static void DeleteDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        // Read-only files (copied from a read-only output, never linked) would stop the delete on Windows.
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
        }

        Directory.Delete(directory, recursive: true);
    }

    private static void CopyDirectory(string source, string target, string[] skip, Counter counter)
    {
        Directory.CreateDirectory(target);
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        bool canLink = true;
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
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
                if (TryCreateHardLink(destination, file))
                {
                    counter.Linked++;
                    counter.LinkedBytes += length;
                    continue;
                }

                // Another volume, or a file system without hard links: the rest won't link either.
                canLink = false;
            }

            File.Copy(file, destination, overwrite: true);
            counter.Copied++;
            counter.CopiedBytes += length;
        }
    }

    private static bool TryCreateHardLink(string link, string existing)
    {
        try
        {
            return OperatingSystem.IsWindows()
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
