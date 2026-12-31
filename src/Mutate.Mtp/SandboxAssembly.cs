using System.Diagnostics;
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

    /// <summary>
    /// Lets the just-in-time compiler optimize an assembly of a Debug build. The compiler would otherwise leave out nearly everything it
    /// can do, inlining first, and each mutant's check would be a call. False when it was free to do so already.
    /// </summary>
    public static bool Optimize(ModuleDefinition module)
    {
        if (NotOptimized(module) is not { } attribute)
        {
            return false;
        }

        module.Assembly.CustomAttributes.Remove(attribute);
        return true;
    }

    /// <summary>Whether <see cref="Optimize"/> makes a difference to the assembly at <paramref name="path"/>.</summary>
    public static bool IsNotOptimized(string path)
    {
        try
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(path);
            return NotOptimized(module) is not null;
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // DebuggableAttribute(DebuggingModes): a Release build has it too, without DisableOptimizations. The old form is (bool tracking, bool notOptimized).
    private static CustomAttribute? NotOptimized(ModuleDefinition module) => module.Assembly?.CustomAttributes.FirstOrDefault(a =>
        a.AttributeType.FullName == "System.Diagnostics.DebuggableAttribute"
        && (a.ConstructorArguments is [{ Value: int modes }] ? ((DebuggableAttribute.DebuggingModes)modes).HasFlag(DebuggableAttribute.DebuggingModes.DisableOptimizations)
            : a.ConstructorArguments is [_, { Value: true }]));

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
