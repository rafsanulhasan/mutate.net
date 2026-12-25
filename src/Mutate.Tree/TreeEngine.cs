using System.Text.Json;
using MutateNet.Core;

namespace MutateNet.Tree;

/// <summary>The mutate-tree-core engine, which finds and places the mutants of Java, C, C++ and PHP code.</summary>
/// <param name="CorePath">The mutate-tree-core binary.</param>
public sealed record TreeEngine(string CorePath)
{
    /// <summary>Points at a mutate-tree-core binary to use instead of the one shipped with the tool.</summary>
    public const string CoreVariable = "MUTATE_TREE_CORE";

    /// <summary>Finds the engine: <c>MUTATE_TREE_CORE</c>, else the one shipped with the tool, else a local build.</summary>
    public static TreeEngine Locate() => Locate(Environment.GetEnvironmentVariable, AppContext.BaseDirectory);

    /// <summary><see cref="Locate()"/> with the given environment and tool folder.</summary>
    internal static TreeEngine Locate(Func<string, string?> variable, string toolDirectory)
    {
        if (variable(CoreVariable) is { Length: > 0 } configured)
        {
            return File.Exists(configured)
                ? new TreeEngine(Path.GetFullPath(configured))
                : throw new InvalidOperationException($"{CoreVariable} points to {configured}, which does not exist.");
        }

        string name = Platform.Executable("mutate-tree-core", OperatingSystem.IsWindows());
        if (NativeBinaries.Bundled("tree", name, toolDirectory) is { } bundled)
        {
            return new TreeEngine(bundled);
        }

        for (DirectoryInfo? directory = new(toolDirectory); directory is not null; directory = directory.Parent)
        {
            string built = Path.Combine(directory.FullName, "rust", "mutate-tree-core", "target", "release", name);
            if (File.Exists(built))
            {
                return new TreeEngine(built);
            }
        }

        throw new InvalidOperationException($"The engine for Java, C, C++ and PHP (mutate-tree-core) was not found. Build rust/mutate-tree-core, or set {CoreVariable}.");
    }

    /// <summary>Every mutator of a language (<c>java</c>, <c>c</c>, <c>cpp</c> or <c>php</c>).</summary>
    public IReadOnlyList<MutatorDescriptor> Mutators(string language)
    {
        string output = RunAsync(["list-mutators", "--language", language], Directory.GetCurrentDirectory(), CancellationToken.None).GetAwaiter().GetResult();
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('\t', 2))
                .Select(parts => new MutatorDescriptor(parts[0], parts[0].Split('.')[0], parts[^1])),
        ];
    }

    /// <summary>Finds the mutants of a project and writes the instrumented files to <see cref="TreeInstrumentation.OutputDirectory"/>.</summary>
    /// <param name="what">The project.</param>
    /// <param name="skip">Mutants to leave out.</param>
    /// <param name="cancellationToken">Stops the engine.</param>
    public async Task<TreeOutput> InstrumentAsync(TreeInstrumentation what, IEnumerable<int> skip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(what);
        string json = await RunAsync(
            [
                "instrument", "--language", what.Language, "--root", what.Root, "--out", what.OutputDirectory,
                .. SelectionArguments(what.Sources, what.Filter),
                .. what.Filter.ExcludeMutators.SelectMany(m => (string[])["--exclude-mutator", m]),
                "--skip", string.Join(',', skip),
            ],
            what.Root,
            cancellationToken).ConfigureAwait(false);
        return TreeOutput.Parse(json);
    }

    /// <summary>The files of a project that can hold mutants, sorted; paths are relative to its folder.</summary>
    /// <param name="language"><c>java</c>, <c>c</c>, <c>cpp</c> or <c>php</c>.</param>
    /// <param name="root">The project's folder.</param>
    /// <param name="sources">The folders and files with production code; empty for all.</param>
    /// <param name="filter">Which files take part.</param>
    /// <param name="cancellationToken">Stops the engine.</param>
    public async Task<IReadOnlyList<string>> FilesAsync(string language, string root, IReadOnlyList<string> sources, MutationFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return JsonSerializer.Deserialize<string[]>(await RunAsync(["files", "--language", language, "--root", root, .. SelectionArguments(sources, filter)], root, cancellationToken).ConfigureAwait(false))!;
    }

    private static IEnumerable<string> SelectionArguments(IReadOnlyList<string> sources, MutationFilter filter) =>
    [
        .. sources.SelectMany(s => (string[])["--source", s]),
        .. filter.IncludeFiles.SelectMany(g => (string[])["--mutate", g]),
        .. filter.ExcludeFiles.SelectMany(g => (string[])["--mutate", "!" + g]),
    ];

    private async Task<string> RunAsync(IEnumerable<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        ProcessResult result = await ProcessRunner.RunAsync(CorePath, arguments, workingDirectory, null, null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? result.Output
            : throw new InvalidOperationException($"mutate-tree-core failed: {result.Error.Trim()}");
    }
}

/// <summary>What to instrument.</summary>
/// <param name="Language"><c>java</c>, <c>c</c>, <c>cpp</c> or <c>php</c>.</param>
/// <param name="Root">The project's folder; file paths and globs are relative to it.</param>
/// <param name="OutputDirectory">Where the instrumented files go, at the same relative paths.</param>
/// <param name="Sources">The folders and files that hold the project's production code, relative to <paramref name="Root"/>; empty for all of it.</param>
/// <param name="Filter">Which files and mutators take part.</param>
public sealed record TreeInstrumentation(string Language, string Root, string OutputDirectory, IReadOnlyList<string> Sources, MutationFilter Filter);

/// <summary>Where a mutant sits in an instrumented file: byte offsets, the end not included.</summary>
/// <param name="Id">The mutant.</param>
/// <param name="Code">Its own code.</param>
/// <param name="Site">The expression or statement it changes, with the original and the other mutants of it.</param>
/// <param name="Member">The enclosing function or declaration.</param>
public sealed record PlacedMutant(int Id, Range Code, Range Site, Range Member);

/// <summary>What the engine found and wrote.</summary>
/// <param name="Mutants">Every mutant, the ones left out included.</param>
/// <param name="Errors">Errors that stopped the engine.</param>
/// <param name="Warnings">Files that were passed over.</param>
/// <param name="Placed">The mutants in each instrumented file, by its relative path.</param>
public sealed record TreeOutput(
    IReadOnlyList<Mutant> Mutants,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, IReadOnlyList<PlacedMutant>> Placed)
{
    /// <summary>Reads the engine's JSON.</summary>
    internal static TreeOutput Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        var placed = new Dictionary<string, IReadOnlyList<PlacedMutant>>(StringComparer.Ordinal);
        foreach (JsonProperty file in root.GetProperty("placed").EnumerateObject())
        {
            placed[file.Name] = [.. file.Value.EnumerateArray().Select(p => new PlacedMutant(p[0].GetInt32(), Between(p, 1), Between(p, 3), Between(p, 5)))];
        }

        return new TreeOutput(
            [.. root.GetProperty("mutants").EnumerateArray().Select(ReadMutant)],
            Strings(root.GetProperty("errors")),
            Strings(root.GetProperty("warnings")),
            placed);

        static Range Between(JsonElement values, int at) => values[at].GetInt32()..values[at + 1].GetInt32();
        static string[] Strings(JsonElement values) => [.. values.EnumerateArray().Select(v => v.GetString()!)];
    }

    private static Mutant ReadMutant(JsonElement m)
    {
        JsonElement location = m.GetProperty("location");
        return new Mutant
        {
            Id = m.GetProperty("id").GetInt32(),
            Key = MutantKey.Parse(m.GetProperty("key").GetString()!),
            MutatorId = m.GetProperty("mutatorId").GetString()!,
            Description = m.GetProperty("description").GetString()!,
            FilePath = m.GetProperty("filePath").GetString()!,
            Location = new SourceLocation(
                location.GetProperty("startLine").GetInt32(),
                location.GetProperty("startColumn").GetInt32(),
                location.GetProperty("endLine").GetInt32(),
                location.GetProperty("endColumn").GetInt32(),
                location.GetProperty("spanStart").GetInt32(),
                location.GetProperty("spanLength").GetInt32()),
            OriginalText = m.GetProperty("originalText").GetString()!,
            ReplacementText = m.GetProperty("replacementText").GetString()!,
            RunsOncePerProcess = m.GetProperty("static").GetBoolean(),
            Status = MutantStatus.Pending,
        };
    }
}
