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
        if (TryRead(path, rewrite) is not { } rewritten)
        {
            return false;
        }

        try
        {
            // The file may be a hard link to the user's build output or NuGet cache: writing into it would change that too,
            // so the link goes and a new file takes its place.
            string replacement = path + ".mutate";
            File.WriteAllBytes(replacement, rewritten);
            File.Move(replacement, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What <paramref name="rewrite"/> makes of the assembly at <paramref name="path"/>, which stays as it is. Null as <see cref="TryRewrite"/> is false.</summary>
    public static byte[]? TryRead(string path, Func<ModuleDefinition, bool> rewrite)
    {
        try
        {
            return Rewrite(path, rewrite);
        }
        catch (Exception ex) when (ex is BadImageFormatException or AssemblyResolutionException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static byte[]? Rewrite(string path, Func<ModuleDefinition, bool> rewrite)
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
                return null;
            }

            // The strong name no longer matches the content. .NET does not check it, but the flag would be a lie.
            module.Attributes &= ~ModuleAttributes.StrongNameSigned;
            module.Write(output);
        }

        return output.ToArray();
    }
}
