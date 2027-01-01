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
using Microsoft.FSharp.Core;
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

    /// <summary>What starts the dotnet command line.</summary>
    internal string DotnetCommand { get; init; } = "dotnet";

    /// <summary>True when <paramref name="projectPath"/> names an .fsproj.</summary>
    public static bool IsProject(string projectPath) =>
        projectPath.EndsWith(ProjectExtension, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<MutationBuildResult> BuildAsync(MutationBuildRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await OffContext.Leave();
        string project = Path.GetFullPath(request.ProjectPath);
        string projectDirectory = Path.GetDirectoryName(project)!;
        var timings = new PhaseTimings();
        string work = Path.Combine(Path.GetFullPath(request.OutputDirectory), "fsharp");
        string sources = Path.Combine(work, "src");
        string binaries = Path.Combine(work, "bin");

        CompilerCommand command;
        string? framework = null;
        IReadOnlyList<string> frameworks = Array.Empty<string>();
        using (timings.Measure("load"))
        {
            try
            {
                IReadOnlyDictionary<string, string> properties = MSBuildProperties ?? new Dictionary<string, string>();
                if (!properties.Keys.Any(TargetFrameworks.IsProperty) && TargetFrameworks.MayBeSeveral(project))
                {
                    (frameworks, string assembly) = await TargetFrameworks.ReadAsync(DotnetCommand, project, properties, cancellationToken);
                    if (frameworks.Count > 1)
                    {
                        framework = request.Frameworks.Pick(assembly, frameworks)!;
                        properties = new Dictionary<string, string>(properties) { [TargetFrameworks.Property] = framework };
                    }
                }

                command = await CompilerCommand.ReadAsync(project, properties, DotnetCommand, cancellationToken);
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

        var filter = new FileSelector(request.Filter);
        Func<string, bool> enabled = FSharpMutators.Selection(request.Filter);
        var files = new List<SourceFile>();
        var mutants = new List<Mutant>();
        IReadOnlyList<MutantExclusion> exclusions;
        IReadOnlyList<ExclusionProblem> exclusionProblems;
        using (timings.Measure("analyze"))
        {
            FSharpChecker checker = FSharpChecker.Create(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
            string[] fsSources = [.. command.Sources.Where(s => s.EndsWith(".fs", StringComparison.OrdinalIgnoreCase))];
            Tuple<FSharpParsingOptions, FSharpList<FSharpDiagnostic>> parsing =
                checker.GetParsingOptionsFromCommandLineArgs(ListModule.OfSeq(command.Sources), ListModule.OfSeq(command.Options), null, null);

            // The type checker says what names mean and at which types they are used. It takes about as long as a compile
            // and saves one: without it, changes that do not fit their types surface as errors of a first compile.
            Task<(FSharpSymbols Symbols, string? Warning)> checking = Task.Run(() => CheckTypes(checker, project, command, cancellationToken), cancellationToken);
            var parsedFiles = new List<(string Source, string Relative, string Text, ParsedInput Tree)>();
            var suppressing = new List<(string File, ParsedInput Tree)>(); // files that are not mutated can hold what counts for the others
            foreach (string source in fsSources)
            {
                string relative = Glob.Normalize(Path.GetRelativePath(projectDirectory, source));
                if (!File.Exists(source))
                {
                    continue;
                }

                string text = await File.ReadAllTextAsync(source, cancellationToken);
                bool included = filter.Includes(relative);
                if (!included && !text.Contains("ExcludeFromMutationCoverage", StringComparison.Ordinal))
                {
                    continue;
                }

                FSharpParseFileResults parsed = Parse(checker, source, text, parsing.Item1, cancellationToken);
                if (parsed.ParseHadErrors)
                {
                    warnings.Add($"{relative} has syntax errors; it is not mutated.");
                    continue;
                }

                suppressing.Add((relative, parsed.ParseTree));
                if (included)
                {
                    parsedFiles.Add((source, relative, text, parsed.ParseTree));
                }
            }

            (FSharpSymbols symbols, string? warning) = await checking;
            if (warning is not null)
            {
                warnings.Add(warning);
            }

            (exclusions, exclusionProblems) = new AttributeExclusions(symbols).Find(suppressing);
            List<FSharpCandidate>[] found = [.. parsedFiles.Select(f => FSharpSchemata.Nestable(FSharpMutantFinder.Find(f.Tree, f.Text, symbols, enabled, request.Filter.IgnoreMethods)))];
            await Parallel.ForAsync(0, found.Length, cancellationToken, (i, token) =>
            {
                found[i] = Placeable(found[i], placed => !Parse(checker, parsedFiles[i].Source, FSharpSchemata.Place(parsedFiles[i].Text, placed).Text, parsing.Item1, token).ParseHadErrors);
                return ValueTask.CompletedTask;
            });

            int nextId = request.FirstMutantId;
            for (int i = 0; i < parsedFiles.Count; i++)
            {
                (string source, string relative, string text, _) = parsedFiles[i];
                List<FSharpCandidate> candidates = found[i];
                if (candidates.Count == 0)
                {
                    continue;
                }

                var file = new SourceFile(source, relative, Path.GetFullPath(Path.Combine(sources, relative)), text);
                file.Mutants.AddRange(candidates.Zip(CreateMutants(relative, text, candidates, nextId)));
                mutants.AddRange(file.Mutants.Select(m => m.Mutant));
                nextId += candidates.Count;
                files.Add(file);
            }
        }

        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(binaries);
        int mutantCount = mutants.Count == 0 ? 0 : mutants.Max(m => m.Id);
        string controlFile = Path.Combine(sources, ControlFileName);
        await File.WriteAllTextAsync(controlFile, ControlSource(mutantCount), cancellationToken);
        string artifact = Path.Combine(binaries, command.TargetFileName);
        var skipped = new Dictionary<int, string>();
        for (int build = 1; ; build++)
        {
            Dictionary<string, (SourceFile File, List<PlacedMutant> Placed)> placedByPath = new(PathComparer);
            foreach (SourceFile file in files)
            {
                (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(file.Text, [.. file.Mutants.Where(m => !m.Mutant.Suppressed && !skipped.ContainsKey(m.Mutant.Id)).Select(m => (m.Candidate, m.Mutant.Id))]);
                Directory.CreateDirectory(Path.GetDirectoryName(file.MutatedPath)!);
                await File.WriteAllTextAsync(file.MutatedPath, text, cancellationToken);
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
                    cancellationToken);
            }

            if (result.ExitCode == 0 && File.Exists(artifact))
            {
                break;
            }

            string output = (result.Output + Environment.NewLine + result.Error).Trim();
            List<CompilerError> errors = [.. ParseErrors(output)];
            Dictionary<int, string> blamed = Blame(errors, placedByPath, skipped, wholeFiles: build >= MaxBuilds - 4);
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
            Exclusions = exclusions,
            ExclusionProblems = exclusionProblems,
            Timings = timings,
            TargetFramework = framework,
            OtherTargetFrameworks = framework is null ? [] : [.. frameworks.Where(f => f != framework)],
        };
    }

    private static FSharpParseFileResults Parse(FSharpChecker checker, string source, string text, FSharpParsingOptions options, CancellationToken cancellationToken) =>
        FSharpAsync.RunSynchronously(checker.ParseFile(source, SourceText.ofString(text), options, FSharpOption<bool>.Some(false), null), null, cancellationToken);

    /// <summary>Type-checks the project as it is. When that fails, only the changes that need no types are made.</summary>
    private static (FSharpSymbols Symbols, string? Warning) CheckTypes(FSharpChecker checker, string project, CompilerCommand command, CancellationToken cancellationToken)
    {
        FSharpProjectOptions options = checker.GetProjectOptionsFromCommandLineArgs(project, [.. command.Options, .. command.Sources], null, null, null);
        FSharpCheckProjectResults results = FSharpAsync.RunSynchronously(checker.ParseAndCheckProject(options, null), null, cancellationToken);
        if (results.HasCriticalErrors)
        {
            string reason = string.Concat(results.Diagnostics.Where(d => d.Severity.IsError).Take(1).Select(d => d.Message));
            return (FSharpSymbols.None, $"{Path.GetFileName(project)} could not be type-checked, so mutators that need types (collection functions, string, date and regex methods, return values) find nothing: {reason}");
        }

        return (new FSharpSymbols(results.GetAllUsesOfAllSymbols(FSharpOption<CancellationToken>.Some(cancellationToken))), null);
    }

    /// <summary>
    /// Leaves out the candidates whose switch the parser rejects: moving code over several lines or into a statement
    /// can break a layout that F# reads by its columns. The rejected ones are found by halving, so a file without any
    /// costs one parse.
    /// </summary>
    internal static List<FSharpCandidate> Placeable(List<FSharpCandidate> candidates, Func<IReadOnlyList<(FSharpCandidate, int)>, bool> parses)
    {
        bool Parses(IEnumerable<FSharpCandidate> chosen) => parses([.. chosen.Select((c, i) => (c, i + 1))]);
        if (candidates.Count == 0 || Parses(candidates))
        {
            return candidates;
        }

        var kept = new List<FSharpCandidate>();
        void Keep(IReadOnlyList<FSharpCandidate> part)
        {
            if (Parses(kept.Concat(part)))
            {
                kept.AddRange(part);
            }
            else if (part.Count > 1)
            {
                Keep([.. part.Take(part.Count / 2)]);
                Keep([.. part.Skip(part.Count / 2)]);
            }
        }

        Keep([.. candidates.Take(candidates.Count / 2)]);
        Keep([.. candidates.Skip(candidates.Count / 2)]);
        HashSet<FSharpCandidate> all = new(kept, ReferenceEqualityComparer.Instance);
        return [.. candidates.Where(all.Contains)];
    }

    private static StringComparer PathComparer { get; } = StringComparer.FromComparison(Platform.PathComparison(OperatingSystem.IsWindows()));

    /// <summary>The mutants of one file, numbered from <paramref name="firstId"/> in the order of their candidates.</summary>
    internal static List<Mutant> CreateMutants(string relative, string text, IReadOnlyList<FSharpCandidate> candidates, int firstId)
    {
        int[] lineStarts = FSharpMutantFinder.LineStarts(text);
        var occurrences = new Dictionary<(string, string, string), int>();
        bool usesThreads = UsesThreads(text);
        return [.. candidates.Select((candidate, i) => CreateMutant(firstId + i, relative, text, lineStarts, candidate, occurrences, usesThreads))];
    }

    /// <summary>
    /// Whether a file works with locks, atomic operations, shared collections or threads (<see cref="Mutant.UsesThreads"/>), by the names in it. For the whole file:
    /// a name too many costs one more run of a survivor's tests, and never a verdict.
    /// </summary>
    internal static bool UsesThreads(string text)
    {
        foreach (System.Text.RegularExpressions.ValueMatch word in Word().EnumerateMatches(text))
        {
            string name = text.Substring(word.Index, word.Length);
            if (name is "lock" or "VolatileField" or "MailboxProcessor" || ThreadingNames.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b[A-Za-z]\w*\b")]
    private static partial System.Text.RegularExpressions.Regex Word();

    private static Mutant CreateMutant(int id, string relative, string text, int[] lineStarts, FSharpCandidate candidate, Dictionary<(string, string, string), int> occurrences, bool usesThreads)
    {
        (int start, int end) = candidate.Shown ?? (candidate.Start, candidate.End);
        (int startLine, int startColumn) = LineColumn(lineStarts, start);
        (int endLine, int endColumn) = LineColumn(lineStarts, end);
        string original = text[start..end];
        string line = (startLine < lineStarts.Length ? text[lineStarts[startLine - 1]..lineStarts[startLine]] : text[lineStarts[startLine - 1]..]).Trim();
        // The key survives edits elsewhere: the line's text, the expression and the change, and which repeat of them it is.
        (string, string, string) identity = (line, original, candidate.MutatorId);
        int occurrence = occurrences.TryGetValue(identity, out int seen) ? seen + 1 : 0;
        occurrences[identity] = occurrence;
        var mutant = new Mutant
        {
            Id = id,
            Key = MutantKeyBuilder.Create().Append("fsharp").Append(relative).Append(line).Append(original).Append(MutatorVersions.KeyOf(candidate.MutatorId)).Append(occurrence).Build(),
            MutatorId = candidate.MutatorId,
            Description = candidate.Description,
            FilePath = relative,
            Location = new SourceLocation(startLine, startColumn, endLine, endColumn, start, end - start),
            OriginalText = original,
            ReplacementText = candidate.Replacement,
            RunsOncePerProcess = candidate.RunsOncePerProcess,
            NeedsFreshHost = candidate.NeedsFreshHost || LeftoverTasks.Leaves(candidate.MutatorId),
            UsesThreads = usesThreads,
            Status = MutantStatus.Pending,
        };
        if (candidate.IgnoredMethod is { } pattern)
        {
            mutant.Suppress(MethodPattern.Reason(pattern));
        }

        return mutant;
    }

    private static (int Line, int Column) LineColumn(int[] lineStarts, int offset)
    {
        int line = FSharpMutantFinder.LineOf(lineStarts, offset);
        return (line, offset - lineStarts[line - 1] + 1);
    }

    /// <summary>The runtime module, sized for the run's mutant ids.</summary>
    internal static string ControlSource(int mutantCount)
    {
        using Stream stream = typeof(FSharpLanguageModule).Assembly.GetManifestResourceStream("MutantControl.fs")!;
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
    /// else every mutant in its file (always, with <paramref name="wholeFiles"/>).
    /// </summary>
    internal static Dictionary<int, string> Blame(
        IReadOnlyList<CompilerError> errors,
        IReadOnlyDictionary<string, (SourceFile File, List<PlacedMutant> Placed)> placed,
        IReadOnlyDictionary<int, string> skipped,
        bool wholeFiles = false)
    {
        var blamed = new Dictionary<int, string>();
        foreach (IGrouping<string, CompilerError> file in errors.GroupBy(e => Path.GetFullPath(e.File), PathComparer))
        {
            if (placed.TryGetValue(file.Key, out (SourceFile File, List<PlacedMutant> Placed) entry) && entry.Placed.Count > 0)
            {
                BlameFile(file, entry.Placed, FSharpMutantFinder.LineStarts(File.ReadAllText(entry.File.MutatedPath)), skipped, wholeFiles, blamed);
            }
        }

        return blamed;
    }

    private static void BlameFile(
        IEnumerable<CompilerError> errors, List<PlacedMutant> placed, int[] lineStarts, IReadOnlyDictionary<int, string> skipped, bool wholeFiles, Dictionary<int, string> blamed)
    {
        foreach (CompilerError error in errors.Where(e => e.Line >= 1 && e.Line <= lineStarts.Length))
        {
            int at = lineStarts[error.Line - 1] + Math.Max(0, error.Column - 1);
            string reason = error.ToString();
            List<PlacedMutant> inside = [.. placed.Where(p => p.SiteStart <= at && at < p.SiteEnd)];
            IEnumerable<PlacedMutant> chosen;
            if (wholeFiles)
            {
                chosen = placed; // the errors keep moving: give up on the files they are in
            }
            else if (inside.Count > 0)
            {
                int innermost = inside.Min(p => p.SiteEnd - p.SiteStart);
                List<PlacedMutant> site = [.. inside.Where(p => p.SiteEnd - p.SiteStart == innermost)];
                List<PlacedMutant> own = [.. site.Where(p => p.CodeStart <= at && at < p.CodeEnd)];
                chosen = own.Count > 0 ? own : site;
            }
            else
            {
                List<PlacedMutant> sameLine = [.. placed.Where(p => FSharpMutantFinder.LineOf(lineStarts, p.SiteStart) <= error.Line && FSharpMutantFinder.LineOf(lineStarts, p.SiteEnd) >= error.Line)];
                chosen = sameLine.Count > 0 ? sameLine : placed;
            }

            foreach (PlacedMutant mutant in chosen)
            {
                if (!skipped.ContainsKey(mutant.Id))
                {
                    blamed.TryAdd(mutant.Id, reason);
                }
            }
        }
    }

    private MutationBuildResult Failed(string project, PhaseTimings timings, params string[] errors) => new()
    {
        ProjectName = Path.GetFileNameWithoutExtension(project),
        ProjectPath = project,
        Language = Language,
        Mutants = [],
        Errors = errors,
        Timings = timings,
    };

    [GeneratedRegex(@"^\s*(?<file>[^\r\n(]+?\.fsi?)\((?<line>\d+),(?<column>\d+)(?:[-,]+\d+,\d+)?\)\s*:\s*error\s+(?<message>FS\d+:[^\r\n]*)\r?$", RegexOptions.Multiline)]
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

/// <summary>
/// Which files take part: the include and exclude globs, relative to the project. Files outside the project's folder
/// (linked from above it, or from another drive, which leaves the path absolute) and generated ones never do.
/// </summary>
internal sealed class FileSelector(MutationFilter filter)
{
    private readonly Glob[] _include = [.. filter.IncludeFiles.Select(p => new Glob(p))];
    private readonly Glob[] _exclude = [.. filter.ExcludeFiles.Select(p => new Glob(p))];

    public bool Includes(string relative) =>
        !relative.StartsWith("obj/", StringComparison.Ordinal)
        && !relative.StartsWith("../", StringComparison.Ordinal)
        && !Path.IsPathRooted(relative)
        && (_include.Length == 0 || _include.Any(g => g.IsMatch(relative)))
        && !_exclude.Any(g => g.IsMatch(relative));
}
