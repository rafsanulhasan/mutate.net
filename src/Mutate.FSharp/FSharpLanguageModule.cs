using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FSharp.Compiler.CodeAnalysis;
using FSharp.Compiler.Diagnostics;
using FSharp.Compiler.Syntax;
using FSharp.Compiler.Text;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Control;
using MutateNet.Core;

namespace MutateNet.FSharp;

/// <summary>
/// The F# language module. It asks MSBuild for the project's fsc command line (a design-time build, as IDEs do),
/// parses the project's files with FSharp.Compiler.Service, writes every mutant into copies of them behind
/// <c>MutantControl.Is</c> (a small F# module it adds first in compile order), and compiles the copies with that same
/// command line into its own output folder. A mutant that does not compile is found from the compiler's positions,
/// left out and marked a compile error, and the compile runs again. The artifact is the mutated assembly, which the
/// Microsoft.Testing.Platform runner swaps into the test project's output exactly as for C#.
/// </summary>
public sealed partial class FSharpLanguageModule : ILanguageModule
{
    private const int MaxBuilds = 12;
    private const string ControlFileName = "MutateNet.MutantControl.g.fs";

    /// <summary>The project file extension that marks an F# project.</summary>
    public const string ProjectExtension = ".fsproj";

    /// <inheritdoc />
    public string Language => "fsharp";

    /// <inheritdoc />
    public IReadOnlyList<MutatorDescriptor> Mutators => FSharpMutators.All;

    /// <summary>MSBuild global properties (Configuration, TargetFramework, ...) used to read the project.</summary>
    public IReadOnlyDictionary<string, string>? MSBuildProperties { get; init; }

    /// <summary>True when <paramref name="projectPath"/> names an .fsproj.</summary>
    public static bool IsProject(string projectPath) =>
        projectPath.EndsWith(ProjectExtension, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string project = Path.GetFullPath(request.ProjectPath);
        string projectDirectory = Path.GetDirectoryName(project)!;
        var timings = new PhaseTimings();
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "fsharp");
        string sources = Path.Combine(work, "src");
        string binaries = Path.Combine(work, "bin");

        CompilerCommand command;
        using (timings.Measure("load"))
        {
            try
            {
                command = await CompilerCommand.ReadAsync(project, MSBuildProperties ?? new Dictionary<string, string>(), cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return Failed(project, timings, ex.Message);
            }
        }

        var warnings = new List<string>();
        if (command.Options.Any(o => o is "--optimize+" or "--optimize" or "-O"))
        {
            warnings.Add("The project compiles F# with optimizations on (a Release build): the test assembly may have inlined small functions from it, and mutants there cannot be seen by the tests. Mutate a Debug build (the default) for exact results.");
        }

        var filter = new FileSelector(projectDirectory, request.Filter);
        bool Enabled(string id) => !request.Filter.ExcludeMutators.Any(p => MutatorMatches(p, id));
        var files = new List<SourceFile>();
        var mutants = new List<Mutant>();
        using (timings.Measure("analyze"))
        {
            FSharpChecker checker = FSharpChecker.Create(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
            string[] fsSources = [.. command.Sources.Where(s => s.EndsWith(".fs", StringComparison.OrdinalIgnoreCase))];
            Tuple<FSharpParsingOptions, FSharpList<FSharpDiagnostic>> parsing =
                checker.GetParsingOptionsFromCommandLineArgs(ListModule.OfSeq(command.Sources), ListModule.OfSeq(command.Options), null, null);
            int nextId = request.FirstMutantId;
            foreach (string source in fsSources)
            {
                string relative = Glob.Normalize(Path.GetRelativePath(projectDirectory, source));
                if (!filter.Includes(relative) || !File.Exists(source))
                {
                    continue;
                }

                string text = await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false);
                FSharpParseFileResults parsed = FSharpAsync.RunSynchronously(
                    checker.ParseFile(source, SourceText.ofString(text), parsing.Item1, null, null), null, cancellationToken);
                if (parsed.ParseHadErrors)
                {
                    warnings.Add($"{relative} has syntax errors; it is not mutated.");
                    continue;
                }

                List<FSharpCandidate> candidates = FSharpSchemata.Nestable(FSharpMutantFinder.Find(parsed.ParseTree, text, Enabled));
                if (candidates.Count == 0)
                {
                    continue;
                }

                var file = new SourceFile(source, relative, Path.Combine(sources, MirrorPath(relative)), text);
                int[] lineStarts = FSharpMutantFinder.LineStarts(text);
                var occurrences = new Dictionary<(string, string, string), int>();
                foreach (FSharpCandidate candidate in candidates)
                {
                    Mutant mutant = CreateMutant(nextId++, relative, text, lineStarts, candidate, occurrences);
                    mutants.Add(mutant);
                    file.Mutants.Add((candidate, mutant));
                }

                files.Add(file);
            }
        }

        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(binaries);
        int mutantCount = mutants.Count == 0 ? 0 : mutants.Max(m => m.Id);
        string controlFile = Path.Combine(sources, ControlFileName);
        await File.WriteAllTextAsync(controlFile, ControlSource(mutantCount), cancellationToken).ConfigureAwait(false);
        string artifact = Path.Combine(binaries, command.TargetFileName);
        var skipped = new Dictionary<int, string>();
        for (int build = 1; ; build++)
        {
            Dictionary<string, (SourceFile File, List<PlacedMutant> Placed)> placedByPath = new(PathComparer);
            foreach (SourceFile file in files)
            {
                (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(file.Text, [.. file.Mutants.Where(m => !skipped.ContainsKey(m.Mutant.Id)).Select(m => (m.Candidate, m.Mutant.Id))]);
                Directory.CreateDirectory(Path.GetDirectoryName(file.MutatedPath)!);
                await File.WriteAllTextAsync(file.MutatedPath, text, cancellationToken).ConfigureAwait(false);
                placedByPath[file.MutatedPath] = (file, placed);
            }

            ProcessResult result;
            using (timings.Measure(build == 1 ? "build" : $"build {build}"))
            {
                result = await command.CompileAsync(
                    artifact,
                    controlFile,
                    files.ToDictionary(f => f.OriginalPath, f => f.MutatedPath, PathComparer),
                    Path.Combine(work, "fsc.rsp"),
                    cancellationToken).ConfigureAwait(false);
            }

            if (result.ExitCode == 0 && File.Exists(artifact))
            {
                break;
            }

            string output = (result.Output + Environment.NewLine + result.Error).Trim();
            List<CompilerError> errors = [.. ParseErrors(output)];
            Dictionary<int, string> blamed = Blame(errors, placedByPath, skipped);
            if (blamed.Count == 0 || build == MaxBuilds)
            {
                string[] shown = [.. errors.Count > 0 ? errors.Take(10).Select(e => e.ToString()) : output.Split('\n').TakeLast(20)];
                return Failed(project, timings, ["The mutated F# project does not compile, and the errors are not in a mutant:", .. shown]);
            }

            foreach ((int id, string message) in blamed)
            {
                skipped.TryAdd(id, message);
            }
        }

        foreach (Mutant mutant in mutants)
        {
            if (skipped.TryGetValue(mutant.Id, out string? reason))
            {
                mutant.Status = MutantStatus.CompileError;
                mutant.StatusReason = reason;
            }
        }

        return new MutationBuildResult
        {
            ProjectName = Path.GetFileNameWithoutExtension(project),
            ProjectPath = project,
            Language = Language,
            Mutants = mutants,
            ArtifactPath = artifact,
            Warnings = warnings,
            Timings = timings,
        };
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A path under the work folder for a file relative to the project (linked files from above it included).</summary>
    private static string MirrorPath(string relative) => relative.Replace("../", "__/", StringComparison.Ordinal);

    private static Mutant CreateMutant(int id, string relative, string text, int[] lineStarts, FSharpCandidate candidate, Dictionary<(string, string, string), int> occurrences)
    {
        (int startLine, int startColumn) = LineColumn(lineStarts, candidate.Start);
        (int endLine, int endColumn) = LineColumn(lineStarts, candidate.End);
        string original = text[candidate.Start..candidate.End];
        int lineEnd = text.IndexOf('\n', lineStarts[startLine - 1]);
        string line = text[lineStarts[startLine - 1]..(lineEnd < 0 ? text.Length : lineEnd)].Trim();
        // The key survives edits elsewhere: the line's text, the expression and the change, and which repeat of them it is.
        (string, string, string) identity = (line, original, candidate.MutatorId);
        int occurrence = occurrences.TryGetValue(identity, out int seen) ? seen + 1 : 0;
        occurrences[identity] = occurrence;
        return new Mutant
        {
            Id = id,
            Key = MutantKeyBuilder.Create().Append("fsharp").Append(relative).Append(line).Append(original).Append(candidate.MutatorId).Append(occurrence).Build(),
            MutatorId = candidate.MutatorId,
            Description = candidate.Description,
            FilePath = relative,
            Location = new SourceLocation(startLine, startColumn, endLine, endColumn, candidate.Start, candidate.End - candidate.Start),
            OriginalText = original,
            ReplacementText = candidate.Replacement,
            RunsOncePerProcess = candidate.RunsOncePerProcess,
            Status = MutantStatus.Pending,
        };
    }

    private static (int Line, int Column) LineColumn(int[] lineStarts, int offset)
    {
        int line = Array.BinarySearch(lineStarts, offset);
        line = line >= 0 ? line : ~line - 1;
        return (line + 1, offset - lineStarts[line] + 1);
    }

    /// <summary>The runtime module, sized for the run's mutant ids.</summary>
    internal static string ControlSource(int mutantCount)
    {
        using Stream stream = typeof(FSharpLanguageModule).Assembly.GetManifestResourceStream("MutantControl.fs")
            ?? throw new InvalidOperationException("The F# MutantControl resource is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("0 (*MUTANT_COUNT*)", mutantCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>Compiler errors (<c>file(line,column): error FS0001: message</c>) in fsc's output.</summary>
    internal static IEnumerable<CompilerError> ParseErrors(string output)
    {
        foreach (Match match in ErrorLine().Matches(output))
        {
            yield return new CompilerError(
                match.Groups["file"].Value.Trim(),
                int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture),
                match.Groups["message"].Value.Trim());
        }
    }

    /// <summary>
    /// The mutants an error points at: the mutant whose branch holds the error, else every mutant of the innermost
    /// switch that holds it, else (an error the schema moved, such as one about layout) every mutant on its line,
    /// else every mutant in its file.
    /// </summary>
    internal static Dictionary<int, string> Blame(
        IReadOnlyList<CompilerError> errors,
        IReadOnlyDictionary<string, (SourceFile File, List<PlacedMutant> Placed)> placed,
        IReadOnlyDictionary<int, string> skipped)
    {
        var blamed = new Dictionary<int, string>();
        var texts = new Dictionary<string, int[]>(PathComparer);
        foreach (CompilerError error in errors)
        {
            if (!placed.TryGetValue(Path.GetFullPath(error.File), out (SourceFile File, List<PlacedMutant> Placed) entry) || entry.Placed.Count == 0)
            {
                continue;
            }

            if (!texts.TryGetValue(entry.File.MutatedPath, out int[]? lineStarts))
            {
                texts[entry.File.MutatedPath] = lineStarts = FSharpMutantFinder.LineStarts(File.ReadAllText(entry.File.MutatedPath));
            }

            if (error.Line < 1 || error.Line > lineStarts.Length)
            {
                continue;
            }

            int lineStart = lineStarts[error.Line - 1];
            int lineEnd = error.Line < lineStarts.Length ? lineStarts[error.Line] : int.MaxValue;
            int at = lineStart + Math.Max(0, error.Column - 1);
            string reason = error.ToString();
            List<PlacedMutant> inside = [.. entry.Placed.Where(p => p.SiteStart <= at && at < p.SiteEnd)];
            IEnumerable<PlacedMutant> chosen;
            if (inside.Count > 0)
            {
                int innermost = inside.Min(p => p.SiteEnd - p.SiteStart);
                List<PlacedMutant> site = [.. inside.Where(p => p.SiteEnd - p.SiteStart == innermost)];
                List<PlacedMutant> own = [.. site.Where(p => p.CodeStart <= at && at < p.CodeEnd)];
                chosen = own.Count > 0 ? own : site;
            }
            else
            {
                List<PlacedMutant> sameLine = [.. entry.Placed.Where(p => p.SiteStart < lineEnd && p.SiteEnd > lineStart)];
                chosen = sameLine.Count > 0 ? sameLine : entry.Placed;
            }

            foreach (PlacedMutant mutant in chosen)
            {
                if (!skipped.ContainsKey(mutant.Id))
                {
                    blamed.TryAdd(mutant.Id, reason);
                }
            }
        }

        return blamed;
    }

    internal static bool MutatorMatches(string pattern, string mutatorId) =>
        pattern == "*"
        || (pattern.EndsWith(".*", StringComparison.Ordinal)
            ? mutatorId.StartsWith(pattern[..^1], StringComparison.Ordinal)
            : string.Equals(pattern, mutatorId, StringComparison.Ordinal));

    private MutationBuildResult Failed(string project, PhaseTimings timings, params string[] errors) => new()
    {
        ProjectName = Path.GetFileNameWithoutExtension(project),
        ProjectPath = project,
        Language = Language,
        Mutants = [],
        Errors = errors,
        Timings = timings,
    };

    [GeneratedRegex(@"^\s*(?<file>[^\r\n(]+?\.fsi?)\((?<line>\d+),(?<column>\d+)(?:[-,]+\d+,\d+)?\)\s*:\s*error\s+(?<message>FS\d+:[^\r\n]*)$", RegexOptions.Multiline)]
    private static partial Regex ErrorLine();
}

/// <summary>A file with mutants: where it is, where its mutated copy goes, and its mutants.</summary>
internal sealed record SourceFile(string OriginalPath, string RelativePath, string MutatedPath, string Text)
{
    public List<(FSharpCandidate Candidate, Mutant Mutant)> Mutants { get; } = [];
}

/// <summary>A compiler error at a file position.</summary>
/// <param name="File">The file as fsc printed it.</param>
/// <param name="Line">1-based line.</param>
/// <param name="Column">1-based column.</param>
/// <param name="Message">The message, with its FS code.</param>
internal sealed record CompilerError(string File, int Line, int Column, string Message)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{System.IO.Path.GetFileName(File)}({Line},{Column}): error {Message}");
}

/// <summary>Which files take part: the include and exclude globs, relative to the project.</summary>
internal sealed class FileSelector(string projectDirectory, MutationFilter filter)
{
    private readonly Glob[] _include = [.. filter.IncludeFiles.Select(p => new Glob(p))];
    private readonly Glob[] _exclude = [.. filter.ExcludeFiles.Select(p => new Glob(p))];

    public string ProjectDirectory { get; } = projectDirectory;

    public bool Includes(string relative) =>
        !relative.StartsWith("obj/", StringComparison.Ordinal)
        && !relative.StartsWith("../", StringComparison.Ordinal)
        && (_include.Length == 0 || _include.Any(g => g.IsMatch(relative)))
        && !_exclude.Any(g => g.IsMatch(relative));
}
