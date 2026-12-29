namespace MutateNet.Cli;

/// <summary>
/// The file globs of a run over several languages. <c>"mutate": ["**/*.cs"]</c>, as <c>init</c> writes it for a C# project,
/// says which C# files to mutate; it does not mean to leave out every file of the other languages.
/// </summary>
internal static class LanguageGlobs
{
    private static readonly Dictionary<string, string> s_components = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp", [".razor"] = "csharp", [".cshtml"] = "csharp",
        [".fs"] = "fsharp",
        [".js"] = "js", [".jsx"] = "js", [".mjs"] = "js", [".cjs"] = "js", [".ts"] = "js", [".tsx"] = "js", [".mts"] = "js", [".cts"] = "js",
        [".rs"] = "rust",
        [".go"] = "go",
        [".py"] = "python",
        [".java"] = "java",
        [".c"] = "cpp", [".cc"] = "cpp", [".cpp"] = "cpp", [".cxx"] = "cpp", [".h"] = "cpp", [".hpp"] = "cpp", [".s"] = "cpp", [".asm"] = "cpp",
        [".php"] = "php",
    };

    /// <summary>The component that mutates files with the extension of <paramref name="path"/>; null when none does.</summary>
    public static string? ComponentOf(string path) => s_components.GetValueOrDefault(Path.GetExtension(path));

    /// <summary>
    /// The command line and config for the projects of <paramref name="component"/>, without the globs that take every file of
    /// another language of the run.
    /// </summary>
    public static (CommandLine CommandLine, MutateConfig Config) For(string component, IReadOnlyCollection<string> languages, CommandLine commandLine, MutateConfig config)
    {
        bool given = commandLine.Values("--mutate").Count > 0;
        MutateConfig own = config.Copy();
        own.Mutate = [.. (given ? commandLine.Values("--mutate") : config.Mutate).Where(g => !IsAllOfAnother(g))];
        return (commandLine.With("--mutate"), own);

        bool IsAllOfAnother(string glob) =>
            glob.StartsWith("**/*.", StringComparison.Ordinal)
            && s_components.TryGetValue(glob["**/*".Length..], out string? of)
            && of != component
            && languages.Contains(of);
    }
}
