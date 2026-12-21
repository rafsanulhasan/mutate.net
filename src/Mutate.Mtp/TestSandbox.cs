namespace MutateNet.Mtp;

/// <summary>A copy of a test project's output with the mutated assembly in place of the original.</summary>
public static class TestSandbox
{
    /// <summary>
    /// Copies the directory of <paramref name="testApplicationPath"/> to <c>sandbox/</c> under
    /// <paramref name="workingDirectory"/> (replacing an earlier copy), then overwrites the file with the mutated
    /// assembly's name, and its .pdb when the mutated one exists. Returns the test application's path in the copy.
    /// </summary>
    public static string Create(string testApplicationPath, string mutatedAssemblyPath, string workingDirectory) =>
        Create(testApplicationPath, [mutatedAssemblyPath], workingDirectory);

    /// <summary>
    /// Like <see cref="Create(string, string, string)"/> with several mutated assemblies (one per project of a
    /// solution): each one that the test output holds replaces the original; the others are skipped. At least one
    /// must be there.
    /// </summary>
    public static string Create(string testApplicationPath, IReadOnlyList<string> mutatedAssemblyPaths, string workingDirectory)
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

        string target = Path.Combine(Path.GetFullPath(workingDirectory), "sandbox");
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        CopyDirectory(source, target);
        foreach (string mutatedAssemblyPath in present)
        {
            string original = Path.Combine(target, Path.GetFileName(mutatedAssemblyPath));
            File.Copy(mutatedAssemblyPath, original, overwrite: true);
            string mutatedPdb = Path.ChangeExtension(mutatedAssemblyPath, ".pdb");
            string originalPdb = Path.ChangeExtension(original, ".pdb");
            if (File.Exists(mutatedPdb))
            {
                File.Copy(mutatedPdb, originalPdb, overwrite: true);
            }
            else if (File.Exists(originalPdb))
            {
                File.Delete(originalPdb);
            }
        }

        return Path.Combine(target, Path.GetFileName(testApplicationPath));
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
        }
    }
}
