using System.Diagnostics;
using MutateNet.Core;

namespace MutateNet.Tree;

/// <summary>An error a compiler gave for an instrumented file.</summary>
/// <param name="File">The file, relative to the instrumented files' folder, with forward slashes.</param>
/// <param name="Line">1-based line; 0 when the compiler gave none.</param>
/// <param name="Column">1-based column in bytes; 0 when the compiler gave none.</param>
/// <param name="Message">The message.</param>
public sealed record SourceError(string File, int Line, int Column, string Message)
{
    /// <summary>
    /// Why a mutant is left out. The position is in the instrumented file, which nobody sees; the mutant has its own.
    /// </summary>
    /// <param name="near">Whether the error is at the mutant itself.</param>
    public string Reason(bool near) => near || File.Length == 0 ? Message : $"{File}: {Message}";

    /// <inheritdoc />
    public override string ToString() => $"{File}:{Line}:{Column}: {Message}";
}

/// <summary>What a compiler made of the instrumented files.</summary>
/// <param name="Succeeded">Whether everything compiled.</param>
/// <param name="Errors">The errors with a position.</param>
/// <param name="Output">What it wrote, for a failure that cannot be blamed on a mutant.</param>
public sealed record CompileOutcome(bool Succeeded, IReadOnlyList<SourceError> Errors, string Output)
{
    /// <summary>Everything compiled.</summary>
    public static CompileOutcome Success { get; } = new(true, [], "");
}

/// <summary>
/// Instruments a project and compiles it, again and again without the mutants that do not compile, until it does.
/// </summary>
public static partial class TreeBuild
{
    private const int MaxBuilds = 25;

    /// <summary>
    /// Runs the engine and <paramref name="compile"/> until the instrumented files compile. Mutants left out on the way
    /// become compile errors. On failure <see cref="TreeOutput.Errors"/> says why.
    /// </summary>
    /// <param name="engine">The engine.</param>
    /// <param name="what">What to instrument.</param>
    /// <param name="compile">Compiles the instrumented files.</param>
    /// <param name="timings">Gets the time of each step.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    public static Task<TreeOutput> RunAsync(
        TreeEngine engine,
        TreeInstrumentation what,
        Func<TreeOutput, CancellationToken, Task<CompileOutcome>> compile,
        PhaseTimings timings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(what);
        return RunAsync((skip, token) => engine.InstrumentAsync(what, skip, token), what.OutputDirectory, compile, timings, cancellationToken);
    }

    /// <summary>The same with any way to find and place mutants, for a project with more than one kind of source.</summary>
    /// <param name="instrument">Writes the instrumented files, without the given mutants. The mutants keep their ids.</param>
    /// <param name="directory">Where the instrumented files are.</param>
    /// <param name="compile">Compiles the instrumented files.</param>
    /// <param name="timings">Gets the time of each step.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    public static async Task<TreeOutput> RunAsync(
        Func<IReadOnlyCollection<int>, CancellationToken, Task<TreeOutput>> instrument,
        string directory,
        Func<TreeOutput, CancellationToken, Task<CompileOutcome>> compile,
        PhaseTimings timings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        ArgumentNullException.ThrowIfNull(compile);
        ArgumentNullException.ThrowIfNull(timings);
        var skipped = new Dictionary<int, string>();
        for (int build = 1; ; build++)
        {
            long start = Stopwatch.GetTimestamp();
            ResourceUse before = ResourceUse.Now();
            TreeOutput output = await instrument(skipped.Keys, cancellationToken).ConfigureAwait(false);
            timings.Add(build == 1 ? "analyze" : $"analyze {build}", Stopwatch.GetElapsedTime(start), ResourceUse.Now() - before);
            if (output.Errors.Count > 0)
            {
                return output;
            }

            CompileOutcome outcome;
            using (timings.Measure(build == 1 ? "compile" : $"compile {build}"))
            {
                outcome = await compile(output, cancellationToken).ConfigureAwait(false);
            }

            if (outcome.Succeeded)
            {
                foreach (Mutant mutant in output.Mutants)
                {
                    if (skipped.TryGetValue(mutant.Id, out string? reason))
                    {
                        mutant.Status = MutantStatus.CompileError;
                        mutant.StatusReason = reason;
                    }
                }

                return output;
            }

            Dictionary<int, string> blamed = Blame(outcome.Errors, output, directory);
            if (blamed.Count == 0 || build == MaxBuilds)
            {
                string[] details = outcome.Errors.Count > 0 ? [.. outcome.Errors.Take(10).Select(e => e.ToString())] : [Tail(outcome.Output)];
                return output with { Errors = ["The mutated project does not compile, and the errors are not in a mutant:", .. details] };
            }

            foreach ((int id, string message) in blamed)
            {
                skipped.TryAdd(id, message);
            }
        }
    }

    /// <summary>
    /// The mutants to leave out for some errors, with the error. Best is the mutant whose own code an error points into,
    /// then the mutants of the smallest site around it. Only when no error is that close and one asks for a constant, those
    /// of the values set once that its line names go; then those of the function around an error (one that changes which
    /// variables are certainly assigned, say), then those of its file, and at last those of all values set once.
    /// </summary>
    internal static Dictionary<int, string> Blame(IReadOnlyList<SourceError> errors, TreeOutput output, string directory)
    {
        var close = new Dictionary<int, string>();
        var member = new Dictionary<int, string>();
        var file = new Dictionary<int, string>();
        foreach (IGrouping<string, SourceError> inFile in errors.GroupBy(e => e.File, StringComparer.Ordinal))
        {
            if (!output.Placed.TryGetValue(inFile.Key, out IReadOnlyList<PlacedMutant>? placed))
            {
                continue;
            }

            byte[] text = File.ReadAllBytes(Path.Combine(directory, inFile.Key));
            int[] lines = LineStarts(text);
            foreach (SourceError error in inFile)
            {
                string message = error.Reason(near: false);
                foreach (PlacedMutant p in placed)
                {
                    file.TryAdd(p.Id, message);
                }

                if (error.Line < 1 || error.Line > lines.Length)
                {
                    continue;
                }

                int lineStart = lines[error.Line - 1];
                int lineEnd = error.Line < lines.Length ? lines[error.Line] : text.Length;
                int at = lineStart + error.Column - 1;
                PlacedMutant[] near = error.Column > 0 ? Smallest(placed, p => p.Code, at) : [];
                if (near.Length == 0 && error.Column > 0)
                {
                    near = Smallest(placed, p => p.Site, at);
                }

                if (near.Length == 0 && error.Column == 0)
                {
                    near = [.. placed.Where(p => p.Code.Start.Value < lineEnd && p.Code.End.Value > lineStart)];
                }

                foreach (PlacedMutant p in near)
                {
                    close.TryAdd(p.Id, error.Reason(near: true));
                }

                foreach (PlacedMutant p in placed.Where(p => p.Member.Start.Value < lineEnd && p.Member.End.Value > lineStart))
                {
                    member.TryAdd(p.Id, message);
                }
            }
        }

        if (close.Count > 0)
        {
            return close;
        }

        HashSet<int> left = [.. output.Placed.Values.SelectMany(p => p).Select(p => p.Id)];
        Mutant[] once = [.. output.Mutants.Where(m => m.RunsOncePerProcess && left.Contains(m.Id))];
        if (errors.FirstOrDefault(e => e.Message.Contains("constant", StringComparison.OrdinalIgnoreCase)) is { } constant && Named(once, errors, output, directory) is { Length: > 0 } values)
        {
            return values.ToDictionary(m => m.Id, _ => constant.Reason(near: false));
        }

        return member.Count > 0 ? member
            : file.Count > 0 ? file
            : errors.Count == 0 ? []
            : once.ToDictionary(m => m.Id, _ => errors[0].Reason(near: false));
    }

    /// <summary>
    /// The mutants of values set once that an error's line names (<c>case LIMIT:</c> needs LIMIT to stay a constant);
    /// all of them when it names none.
    /// </summary>
    private static Mutant[] Named(Mutant[] once, IReadOnlyList<SourceError> errors, TreeOutput output, string directory)
    {
        var texts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (SourceError error in errors.Where(e => e.File.Length > 0 && e.Line > 0))
        {
            byte[]? text = Text(error.File);
            int[] lines = text is null ? [] : LineStarts(text);
            if (error.Line <= lines.Length)
            {
                int end = error.Line < lines.Length ? lines[error.Line] : text!.Length;
                names.UnionWith(Words(text!, lines[error.Line - 1]..end));
            }
        }

        Dictionary<int, HashSet<string>> members = output.Placed
            .SelectMany(f => f.Value.Select(p => (p.Id, Words: Text(f.Key) is { } text ? Words(text, p.Member) : [])))
            .Where(p => once.Any(m => m.Id == p.Id))
            .ToDictionary(p => p.Id, p => p.Words);
        Mutant[] named = [.. once.Where(m => members[m.Id].Overlaps(names))];
        return named.Length > 0 ? named : once;

        byte[]? Text(string file) =>
            texts.TryGetValue(file, out byte[]? known) ? known
            : File.Exists(Path.Combine(directory, file)) ? texts[file] = File.ReadAllBytes(Path.Combine(directory, file))
            : null;

        static HashSet<string> Words(byte[] text, Range range) =>
            [.. WordPattern().Matches(System.Text.Encoding.UTF8.GetString(text.AsSpan(range))).Select(m => m.Value).Where(w => w is not ("static" or "final" or "public" or "private" or "protected" or "int" or "long" or "case" or "String" or "mutatenet" or "Switch" or "on" or "char" or "short" or "byte" or "boolean" or "true" or "false"))];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"[A-Za-z_$][\w$]*")]
    private static partial System.Text.RegularExpressions.Regex WordPattern();

    /// <summary>The mutants whose range holds <paramref name="at"/> and is the shortest that does.</summary>
    private static PlacedMutant[] Smallest(IReadOnlyList<PlacedMutant> placed, Func<PlacedMutant, Range> range, int at)
    {
        PlacedMutant[] around = [.. placed.Where(p => range(p).Start.Value <= at && at < range(p).End.Value)];
        if (around.Length == 0)
        {
            return around;
        }

        int least = around.Min(p => Length(range(p)));
        return [.. around.Where(p => Length(range(p)) == least)];

        static int Length(Range r) => r.End.Value - r.Start.Value;
    }

    private static int[] LineStarts(byte[] text)
    {
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == (byte)'\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    /// <summary>The end of a tool's output, where it says what went wrong.</summary>
    public static string Tail(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string trimmed = text.Trim();
        return trimmed.Length <= 3000 ? trimmed : "..." + trimmed[^3000..];
    }

    /// <summary>Copies a folder, leaving out the folders named in <paramref name="without"/> and the run's own output.</summary>
    public static void Copy(string from, string to, string outputDirectory, IReadOnlySet<string> without)
    {
        ArgumentNullException.ThrowIfNull(without);
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is null || info.ResolveLinkTarget(returnFinalTarget: true) is { Exists: true })
            {
                File.Copy(file, Path.Combine(to, info.Name), overwrite: true);
            }
        }

        foreach (string directory in Directory.EnumerateDirectories(from))
        {
            string name = Path.GetFileName(directory);
            if (name is not (".git" or ".mutate")
                && !without.Contains(name)
                && !string.Equals(Path.GetFullPath(directory), outputDirectory, Platform.PathComparison(OperatingSystem.IsWindows())))
            {
                Copy(directory, Path.Combine(to, name), outputDirectory, without);
            }
        }
    }

    /// <summary>A failed build.</summary>
    public static MutationBuildResult Failed(string language, string projectPath, PhaseTimings timings, IReadOnlyList<string> errors) => new()
    {
        ProjectName = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(projectPath)))!,
        ProjectPath = projectPath,
        Language = language,
        Mutants = [],
        Errors = errors,
        Timings = timings,
    };
}

/// <summary>A project's tests could not be run at all, with no mutant active.</summary>
public sealed class TreeRunFailedException(string message) : Exception(message);
