using Mono.Cecil;

namespace MutateNet.Mtp;

/// <summary>Rewrites a library in the sandbox, which can be a hard link to the user's build output or NuGet cache.</summary>
internal static class SandboxAssembly
{
    /// <summary>
    /// Replaces the assembly at <paramref name="path"/> with what <paramref name="rewrite"/> makes of it. False, with the file
    /// as it was, when <paramref name="rewrite"/> returns false or the assembly cannot be read or written.
    /// </summary>
    public static bool TryRewrite(string path, Func<ModuleDefinition, bool> rewrite)
    {
        try
        {
            return Rewrite(path, rewrite);
        }
        catch (Exception ex) when (ex is BadImageFormatException or AssemblyResolutionException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool Rewrite(string path, Func<ModuleDefinition, bool> rewrite)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path)!);
        using var output = new MemoryStream();
        // From memory, so that the file can be replaced.
        using (var input = new MemoryStream(File.ReadAllBytes(path)))
        using (ModuleDefinition module = ModuleDefinition.ReadModule(input, new ReaderParameters { AssemblyResolver = resolver }))
        {
            if (!rewrite(module))
            {
                return false;
            }

            // The strong name no longer matches the content. .NET does not check it, but the flag would be a lie.
            module.Attributes &= ~ModuleAttributes.StrongNameSigned;
            module.Write(output);
        }

        // The file may be a hard link to the user's build output or NuGet cache: writing into it would change that too,
        // so the link goes and a new file takes its place.
        string replacement = path + ".mutate";
        File.WriteAllBytes(replacement, output.ToArray());
        File.Move(replacement, path, overwrite: true);
        return true;
    }
}
