using System.Runtime.InteropServices;
using MutateNet.Core;

namespace MutateNet.Compiled;

/// <summary>A kind of compiled code, with the engine that mutates it. All engines take the same requests.</summary>
public sealed class CompiledKind
{
    private static readonly OSPlatform s_system = OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsMacOS() ? OSPlatform.OSX : OSPlatform.Linux;

    private CompiledKind(string component, string title, string file, Func<string, bool> isProgram)
    {
        Component = component;
        Title = title;
        File = file;
        IsProgram = isProgram;
        EngineName = $"mutate-{component}-core";
        EngineVariable = $"MUTATE_{component.ToUpperInvariant()}_CORE";
    }

    /// <summary>WebAssembly modules. The engine holds the runtime too, so a run needs nothing else.</summary>
    public static CompiledKind Wasm { get; } = new("wasm", "WebAssembly", "WebAssembly module", path => path.EndsWith(".wasm", StringComparison.OrdinalIgnoreCase));

    /// <summary>Programs in machine code. The engine changes them in memory while it starts them.</summary>
    public static CompiledKind Native { get; } = new("native", "machine code", "Program", path => IsNativeProgram(path, s_system));

    /// <summary>
    /// The LLVM IR that clang and rustc make on the way to machine code. It exists only while they run, so the engine
    /// is given the project's build command instead of files.
    /// </summary>
    public static CompiledKind Llvm { get; } = new("llvm", "LLVM IR", "Program", path => IsNativeProgram(path, s_system));

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<CompiledKind> All { get; } = [Wasm, Native, Llvm];

    /// <summary>The component and language, and the first part of its mutators' ids: <c>wasm</c>, <c>native</c> or <c>llvm</c>.</summary>
    public string Component { get; }

    /// <summary>The command-line option that names the files, or the build command.</summary>
    public string Option => "--" + Component;

    /// <summary>What it is called in a sentence.</summary>
    public string Title { get; }

    /// <summary>What one of its files is called.</summary>
    public string File { get; }

    /// <summary>The engine's file name, without <c>.exe</c>.</summary>
    public string EngineName { get; }

    /// <summary>The environment variable that names an engine to use instead of the one shipped with the tool.</summary>
    public string EngineVariable { get; }

    /// <summary>Whether a file a glob found is one of this kind.</summary>
    internal Func<string, bool> IsProgram { get; }

    /// <summary>
    /// An executable file of the system's own kind: ELF, Mach-O on macOS, an <c>.exe</c> on Windows. A build folder also holds
    /// libraries, object files, debug information and, on macOS, the hidden copies the engine runs.
    /// </summary>
    internal static bool IsNativeProgram(string path, OSPlatform system)
    {
        bool windows = system == OSPlatform.Windows;
        bool named = windows
            ? Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            : Path.GetExtension(path) is not (".so" or ".dylib" or ".o") && !Path.GetFileName(path).StartsWith('.') && (OperatingSystem.IsWindows() || (System.IO.File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0);
        if (!named)
        {
            return false;
        }

        ReadOnlySpan<byte> expected = windows ? "MZ"u8 : system == OSPlatform.OSX ? [0xCF, 0xFA, 0xED, 0xFE] : "\u007fELF"u8;

        using FileStream file = System.IO.File.OpenRead(path);
        Span<byte> start = stackalloc byte[expected.Length];
        return file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual(expected);
    }
}
