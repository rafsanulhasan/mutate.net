using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using MutateNet.Core;
using MutateNet.CSharp.Exclusions;
using MutateNet.CSharp.Il;
using MutateNet.CSharp.Mutators;
using MutateNet.CSharp.Placement;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp;

/// <summary>Options for mutating one compilation.</summary>
public sealed class CSharpMutationOptions
{
    /// <summary>The project directory; file paths in mutants and globs are relative to it.</summary>
    public string? ProjectDirectory { get; init; }

    /// <summary>Which files and mutators take part.</summary>
    public MutationFilter Filter { get; init; } = MutationFilter.All;

    /// <summary>The first mutant's id; the rest follow. Above 1 when several mutated assemblies share a test host.</summary>
    public int FirstMutantId { get; init; } = 1;

    /// <summary>How many times compile errors may be rolled back before giving up.</summary>
    public int MaxRollbackRounds { get; init; } = 4;

    /// <summary>Which code is mutated in IL after the emit (default: none).</summary>
    public IlMutationMode IlMutation { get; init; } = IlMutationMode.Off;

    /// <summary>
    /// The paths of the trees source generators produced. Null: a tree is taken as generator output when its path is
    /// relative (as a generator driver names them) or the file is otherwise generated.
    /// </summary>
    public IReadOnlySet<string>? GeneratorOutput { get; init; }

    /// <summary>Reads a <c>.razor</c> file by the path Razor recorded in its output; null when it is missing. Default: from disk.</summary>
    public Func<string, Microsoft.CodeAnalysis.Text.SourceText?> ReadRazorFile { get; init; } = RazorDocument.ReadFile;
}

/// <summary>The mutated compilation and every mutant in it.</summary>
public sealed class CSharpMutationResult
{
    /// <summary>The compilation with every surviving mutant placed and the runtime switch added.</summary>
    public required CSharpCompilation Compilation { get; set; }

    /// <summary>All mutants in id order, including ignored and compile-error ones.</summary>
    public required IReadOnlyList<Mutant> Mutants { get; init; }

    /// <summary>Compile errors that could not be attributed to a mutant (set by <see cref="MutationEngine.Emit"/>).</summary>
    public required IReadOnlyList<Diagnostic> UnresolvedErrors { get; set; }

    /// <summary>How many rollback rounds the emit needed (0 when every mutant compiled first time).</summary>
    public required int RollbackRounds { get; set; }

    /// <summary>The text of generated files that hold IL mutants, by their path in the report (set by <see cref="MutationEngine.Emit"/>).</summary>
    public IReadOnlyDictionary<string, string> SourceTexts { get; internal set; } = new Dictionary<string, string>();

    /// <summary>Mutants the equivalent-mutant filters dropped: generated, never placed, not in <see cref="Mutants"/>.</summary>
    public IReadOnlyList<EquivalentMutant> EquivalentMutants { get; init; } = [];

    /// <summary>What attributes and Stryker's comments leave out. The mutants know it already; the names are still to be checked.</summary>
    public IReadOnlyList<MutantExclusion> Exclusions { get; init; } = [];

    /// <summary>What is wrong with those.</summary>
    public IReadOnlyList<ExclusionProblem> ExclusionProblems { get; init; } = [];

    /// <summary>The same with the comments of the mutated files.</summary>
    internal MutantExclusions LeftOut { get; init; } = new([]);

    /// <summary>Things worth telling the user that did not stop the emit (set by <see cref="MutationEngine.Emit"/>).</summary>
    public IReadOnlyList<string> Warnings { get; internal set; } = [];

    internal RollbackState State { get; init; } = null!;

    internal IlState Il { get; init; } = null!;
}

/// <summary>What the emit needs to mutate the assembly in IL.</summary>
internal sealed record IlState(IlMutationMode Mode, FileFilter Files, MutationFilter Filter, IReadOnlySet<string>? GeneratorOutput, List<Mutant> Mutants, PhaseTimings Timings, HashSet<string> SourceMutated, int FirstMutantId = 1)
{
    public bool Done { get; set; }
}

/// <summary>The outcome of emitting a mutated compilation.</summary>
/// <param name="Success">True when the assembly was written.</param>
/// <param name="Errors">Errors that stopped the emit.</param>
public sealed record CSharpEmitOutcome(bool Success, IReadOnlyList<Diagnostic> Errors);

/// <summary>What the emit needs to re-place trees when it rolls mutants back.</summary>
internal sealed record RollbackState(
    SyntaxTree[] AllTrees,
    int[] Targets,
    List<(int Id, GeneratedMutation Mutation)>[] Placed,
    SyntaxTree[] PlacedTrees,
    Dictionary<SyntaxNode, FieldMutants>[] Reads,
    HashSet<int> CoveredByReads,
    int MaxRounds,
    int FirstMutantId = 1,
    Interceptors? Interceptors = null);

/// <summary>
/// Turns a compilation into one mutated compilation: generate mutants per tree in parallel, give them ids
/// and place them as schemata. <see cref="Emit"/> compiles it and rolls back only mutants that do not compile.
/// </summary>
public static class MutationEngine
{
    private const string RuntimeResourceName = "MutateNet.Runtime.MutantControl.cs";
    private const string RuntimePath = "MutateNet.Runtime/MutantControl.g.cs";
    private const string RuntimeCountPath = "MutateNet.Runtime/MutantControl.Count.g.cs";

    private const string PropertyRuntimeResourceName = "MutateNet.Runtime.PropertyMutants.cs";
    private const string PropertyRuntimePath = "MutateNet.Runtime/PropertyMutants.g.cs";

    // Analyzers and other tools leave the added files alone.
    private const string RuntimeHeader = "// <auto-generated>\n// Added to the assembly by mutate.net to switch mutants at runtime. Not part of the project's source.\n// </auto-generated>\n";

    private static readonly Lazy<string> s_runtimeSource = new(() => LoadRuntimeSource(RuntimeResourceName));
    private static readonly Lazy<string> s_propertyRuntimeSource = new(() => LoadRuntimeSource(PropertyRuntimeResourceName));

    /// <summary>Every mutator id the engine knows.</summary>
    public static IReadOnlyList<MutatorDescriptor> Mutators { get; } = [.. MutatorCatalog.Default.Descriptors, .. IlMutators.Descriptors, .. Architecture.ArchitectureMutators.Descriptors];

    /// <summary>Every equivalent-mutant filter: mutants they prove unable to change behaviour are not placed.</summary>
    public static IReadOnlyList<MutatorDescriptor> EquivalentFilters => Equivalence.EquivalentMutantFilters.Descriptors;

    /// <summary>Mutates a compilation.</summary>
    public static CSharpMutationResult Mutate(
        CSharpCompilation compilation,
        CSharpMutationOptions options,
        PhaseTimings? timings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(options);
        timings ??= new PhaseTimings();

        Interceptors? interceptors = Interceptors.Track(ref compilation, cancellationToken);
        var fileFilter = new FileFilter(options.ProjectDirectory, options.Filter);
        SyntaxTree[] allTrees = [.. compilation.SyntaxTrees];

        // Razor compiles a .razor or .cshtml file to a generated tree that maps back to it: those trees stand for the files.
        var razorByTree = new Dictionary<int, RazorDocument>();
        for (int i = 0; i < allTrees.Length && options.IlMutation != IlMutationMode.All; i++)
        {
            if (fileFilter.IncludedRazorFile(allTrees[i], cancellationToken) is { } path
                && RazorDocument.Open(allTrees[i], path, options.ReadRazorFile, cancellationToken) is { } document)
            {
                razorByTree.Add(i, document);
            }
        }

        int[] targets = [.. Enumerable.Range(0, allTrees.Length)
            .Where(i => options.IlMutation != IlMutationMode.All
                && (razorByTree.ContainsKey(i)
                    || (options.GeneratorOutput?.Contains(allTrees[i].FilePath) != true && fileFilter.Includes(allTrees[i], cancellationToken))))
            .OrderBy(i => allTrees[i].FilePath, StringComparer.Ordinal)];
        RazorDocument?[] razor = [.. targets.Select(i => razorByTree.GetValueOrDefault(i))];
        string[] relativePaths = [.. targets.Select((tree, i) => fileFilter.RelativePath(razor[i]?.Path ?? allTrees[tree].FilePath))];

        using (timings.Measure("bind-refs"))
        {
            _ = compilation.GetSpecialType(SpecialType.System_Object);
        }

        // 1. Generate, in parallel, one task per file.
        var perTree = new List<GeneratedMutation>[targets.Length];
        var keys = new MutantKey[targets.Length][];
        var equivalent = new List<FilteredMutation>?[targets.Length];
        var lazyState = new LazyStaticState[targets.Length];
        var threaded = new ThreadedCode[targets.Length];
        var parallel = new ParallelOptions { CancellationToken = cancellationToken };
        using (timings.Measure("generate"))
        {
            Func<string, bool> enabled = MutatorSelection.For(options.Filter);
            Func<string, bool> filterEnabled = id => !options.Filter.DisabledEquivalentFilters.Any(p => MutatorPattern.Matches(p, id));
            Parallel.For(0, targets.Length, parallel, i =>
            {
                SyntaxTree tree = allTrees[targets[i]];
                SemanticModel model = compilation.GetSemanticModel(tree);
                equivalent[i] = options.Filter.KeepEquivalent ? null : [];
                perTree[i] = MutantGenerator.Generate(tree, model, MutatorCatalog.Default, enabled, equivalent[i], filterEnabled, razor[i], cancellationToken);
                keys[i] = MutantKeys.Compute(relativePaths[i], perTree[i]);
                lazyState[i] = LazyStaticState.Find(model, cancellationToken);
                threaded[i] = new ThreadedCode(tree.GetRoot(cancellationToken));
            });
        }

        Dictionary<SyntaxTree, RazorDocument> documents = razorByTree.ToDictionary(r => allTrees[r.Key], r => r.Value);
        var exclusions = new List<MutantExclusion>();
        var exclusionProblems = new List<ExclusionProblem>();
        MutantExclusions leftOut;
        using (timings.Measure("exclusions"))
        {
            (IReadOnlyList<MutantExclusion> attributes, IReadOnlyList<ExclusionProblem> problems) = new AttributeExclusions(
                compilation,
                tree => documents.TryGetValue(tree, out RazorDocument? document) ? fileFilter.RelativePath(document.Path) : ReportPath(tree, fileFilter, options.GeneratorOutput),
                documents,
                cancellationToken).Find();
            exclusions.AddRange(attributes);
            exclusionProblems.AddRange(problems);
            var comments = new List<MutantExclusion>();
            for (int i = 0; i < targets.Length; i++)
            {
                SyntaxTree tree = allTrees[targets[i]];
                comments.AddRange(SuppressionComments.Read(relativePaths[i], (razor[i]?.Text ?? tree.GetText(cancellationToken)).ToString()).Exclusions);
                if (razor[i] is null)
                {
                    (IReadOnlyList<MutantExclusion> stryker, problems) = StrykerComments.Find(relativePaths[i], tree, cancellationToken);
                    exclusions.AddRange(stryker);
                    exclusionProblems.AddRange(problems);
                }
            }

            leftOut = new MutantExclusions(exclusions.Concat(comments));
        }

        var ignoredMethods = new IgnoredMethods(options.Filter.IgnoreMethods);
        var equivalentMutants = new List<EquivalentMutant>();
        for (int i = 0; i < targets.Length; i++)
        {
            foreach (FilteredMutation filtered in equivalent[i] ?? [])
            {
                GeneratedMutation mutation = filtered.Mutation;
                equivalentMutants.Add(new EquivalentMutant(
                    relativePaths[i],
                    Locate(allTrees[targets[i]], razor[i], mutation).StartLine,
                    mutation.MutatorId,
                    filtered.FilterId,
                    OriginalText(razor[i], mutation),
                    mutation.Replacement.NormalizeWhitespace().ToString()));
            }
        }

        // 2. Ids are assigned in file-path then source order, so they are deterministic.
        var mutants = new List<Mutant>();
        var placed = new List<(int Id, GeneratedMutation Mutation)>[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            SyntaxTree tree = allTrees[targets[i]];
            placed[i] = new(perTree[i].Count);
            for (int j = 0; j < perTree[i].Count; j++)
            {
                GeneratedMutation mutation = perTree[i][j] with { LeftOut = LeftOut(tree, razor[i], relativePaths[i], perTree[i][j]) };
                int id = options.FirstMutantId + mutants.Count;
                Mutant mutant = CreateMutant(id, keys[i][j], relativePaths[i], tree, razor[i], mutation, lazyState[i].IsKeptFromFilling(mutation.Mutated), threaded[i].Contains(mutation.Mutated));
                mutants.Add(mutant);
                if (mutation.LeftOut is null)
                {
                    placed[i].Add((id, mutation));
                }
            }
        }

        string? LeftOut(SyntaxTree tree, RazorDocument? document, string path, GeneratedMutation mutation)
        {
            if (ignoredMethods.Find(mutation.Mutated) is { } pattern)
            {
                return MethodPattern.Reason(pattern);
            }

            SourceLocation place = Locate(tree, document, mutation);
            return leftOut.Find(path, place.StartLine, place.StartColumn, mutation.MutatorId) is { Enables: false } exclusion ? exclusion.StatusReason : null;
        }

        // The mutants of a static field are covered by the tests that read it, where every read is known.
        var coveredByReads = new HashSet<int>();
        Dictionary<SyntaxNode, FieldMutants>[] reads;
        using (timings.Measure("static-reads"))
        {
            reads = FindReads(compilation, [.. targets.Select(t => allTrees[t])], razor, placed, coveredByReads, cancellationToken);
        }

        foreach (int id in coveredByReads)
        {
            mutants[id - options.FirstMutantId].CoveredByReads = true;
        }

        // 3. Place mutants as schemata and add the runtime switch.
        var placedTrees = new SyntaxTree[targets.Length];
        using (timings.Measure("place"))
        {
            Parallel.For(0, targets.Length, parallel, i =>
                placedTrees[i] = PlaceTree(allTrees[targets[i]], placed[i], reads[i], coveredByReads, cancellationToken));
        }

        SyntaxTree[] newTrees = [.. allTrees];
        for (int i = 0; i < targets.Length; i++)
        {
            newTrees[targets[i]] = placedTrees[i];
        }

        var parseOptions = (CSharpParseOptions?)allTrees.FirstOrDefault()?.Options;
        CSharpCompilation mutated = compilation
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(newTrees)
            .AddSyntaxTrees(RuntimeTrees(parseOptions, options.FirstMutantId - 1 + mutants.Count, mutants.Any(m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal))))
            .WithOptions(RelaxDiagnostics(compilation.Options).WithAllowUnsafe(true));
        mutated = interceptors?.Apply(mutated, cancellationToken) ?? mutated;

        return new CSharpMutationResult
        {
            Compilation = mutated,
            Mutants = mutants,
            EquivalentMutants = equivalentMutants,
            Exclusions = exclusions,
            ExclusionProblems = exclusionProblems,
            LeftOut = leftOut,
            UnresolvedErrors = [],
            RollbackRounds = 0,
            State = new RollbackState(allTrees, targets, placed, placedTrees, reads, coveredByReads, options.MaxRollbackRounds, options.FirstMutantId, interceptors),
            Il = new IlState(options.IlMutation, fileFilter, options.Filter, options.GeneratorOutput, mutants, timings, [.. targets.Select(i => allTrees[i].FilePath)], options.FirstMutantId),
        };
    }

    /// <summary>
    /// Emits the mutated compilation. Placement guards make compile errors rare, so this compiles once
    /// optimistically instead of checking every mutated file first. When the emit fails, each error is
    /// traced to its mutant, only those mutants are removed (marked <see cref="MutantStatus.CompileError"/>)
    /// and the emit is retried. The streams are written only once an emit succeeds.
    /// </summary>
    /// <remarks>
    /// With IL mutation on, the emitted assembly is then rewritten (timed as <c>il</c> in the timings given to
    /// <see cref="Mutate"/>, as a part of the emit), and the IL mutants are added to <see cref="CSharpMutationResult.Mutants"/>.
    /// </remarks>
    public static CSharpEmitOutcome Emit(CSharpMutationResult result, Stream peStream, Stream? pdbStream, CancellationToken cancellationToken = default) =>
        EmitWith([], result, peStream, pdbStream, cancellationToken);

    /// <summary><see cref="Emit"/> with <paramref name="resources"/> embedded in the assembly.</summary>
    internal static CSharpEmitOutcome EmitWith(IReadOnlyList<ResourceDescription> resources, CSharpMutationResult result, Stream peStream, Stream? pdbStream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(peStream);
        var emitOptions = new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb);
        RollbackState state = result.State;

        while (true)
        {
            bool il = result.Il is { Mode: not IlMutationMode.Off, Done: false };
            using var pe = new MemoryStream();
            using MemoryStream? pdb = pdbStream is null && !il ? null : new MemoryStream();
            EmitResult emit = result.Compilation.Emit(pe, pdb, manifestResources: resources, options: emitOptions, cancellationToken: cancellationToken);
            if (emit.Success)
            {
                byte[] assembly = pe.ToArray();
                byte[]? symbols = pdb?.ToArray();
                if (il)
                {
                    using (result.Il.Timings.Measure("il"))
                    {
                        (assembly, symbols) = MutateIl(result, assembly, symbols!, cancellationToken);
                    }
                }

                peStream.Write(assembly);
                if (pdbStream is not null)
                {
                    pdbStream.Write(symbols);
                }

                return new CSharpEmitOutcome(true, []);
            }

            var toDrop = new Dictionary<int, string>();
            var unresolved = new List<Diagnostic>();
            var placedIndex = new Dictionary<SyntaxTree, int>();
            for (int i = 0; i < state.PlacedTrees.Length; i++)
            {
                placedIndex[state.PlacedTrees[i]] = i;
            }

            // A recorded read may be what does not compile, and it is not a mutant that could be blamed: without those first.
            if (StopRecordingReads(result, emit.Diagnostics, placedIndex, cancellationToken))
            {
                continue;
            }

            // Finding the mutants to blame compiles a member again and again, so the errors are looked at side by side. Several errors
            // in one member have the same mutants to look through: those are looked through once.
            Diagnostic[] errors = [.. emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)];
            var isolated = new ConcurrentDictionary<(int Tree, string Ids), Lazy<int[]>>();
            int[] Isolate(int tree, int[] ids) => isolated.GetOrAdd(
                (tree, string.Join(',', ids)),
                _ => new Lazy<int[]>(() => Failing(ids, some => MemberFails(result, tree, some, cancellationToken)))).Value;
            var blamed = new int[errors.Length][];
            Parallel.For(0, errors.Length, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
                blamed[i] = errors[i].Location.SourceTree is { } errorTree && placedIndex.TryGetValue(errorTree, out int treeIndex)
                    ? Attribute(errors[i], errorTree.GetRoot(cancellationToken), ids => Isolate(treeIndex, ids))
                    : Interceptors.CallOf(errors[i], result.Compilation, cancellationToken) is { } intercepted
                        ? MutantsAround(intercepted.Call)
                        : []);

            foreach ((Diagnostic diagnostic, int[] culprits) in errors.Zip(blamed))
            {
                if (culprits.Length == 0)
                {
                    unresolved.Add(diagnostic);
                }

                foreach (int id in culprits)
                {
                    toDrop.TryAdd(id, $"{diagnostic.Id}: {diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
                }
            }

            if (unresolved.Count > 0 || toDrop.Count == 0 || result.RollbackRounds >= state.MaxRounds)
            {
                result.UnresolvedErrors = unresolved.Count > 0 ? unresolved : errors;
                return new CSharpEmitOutcome(false, result.UnresolvedErrors);
            }

            result.RollbackRounds++;
            foreach (var (id, reason) in toDrop)
            {
                Mutant mutant = result.Mutants[id - state.FirstMutantId];
                (mutant.Status, mutant.StatusReason) = (MutantStatus.CompileError, reason);
            }

            PlaceAgain(result, i => state.Placed[i].RemoveAll(p => toDrop.ContainsKey(p.Id)) > 0, cancellationToken);
        }
    }

    /// <summary>Places the trees that <paramref name="changed"/> names, by their index, as the rollback state now says.</summary>
    private static void PlaceAgain(CSharpMutationResult result, Func<int, bool> changed, CancellationToken cancellationToken)
    {
        RollbackState state = result.State;
        CSharpCompilation compilation = result.Compilation;
        foreach (int i in Enumerable.Range(0, state.Targets.Length).Where(changed))
        {
            SyntaxTree newTree = PlaceTree(state.AllTrees[state.Targets[i]], state.Placed[i], state.Reads[i], state.CoveredByReads, cancellationToken);
            compilation = compilation.ReplaceSyntaxTree(state.PlacedTrees[i], newTree);
            state.PlacedTrees[i] = newTree;
        }

        result.Compilation = state.Interceptors?.Apply(compilation, cancellationToken) ?? compilation;
    }

    /// <summary>
    /// Stops recording the reads of the fields that a member with an error reads: their mutants run every test, as other static mutants do.
    /// False when there are none.
    /// </summary>
    private static bool StopRecordingReads(CSharpMutationResult result, IEnumerable<Diagnostic> diagnostics, Dictionary<SyntaxTree, int> placedIndex, CancellationToken cancellationToken)
    {
        RollbackState state = result.State;
        var fields = new HashSet<FieldMutants>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error
                && diagnostic.Location.SourceTree is { } tree
                && placedIndex.ContainsKey(tree)
                && MemberOf(tree.GetRoot(cancellationToken).FindNode(diagnostic.Location.SourceSpan)) is { } member)
            {
                fields.UnionWith(MutantPlacer.RecordedReads(member));
            }
        }

        if (fields.Count == 0)
        {
            return false;
        }

        bool Stopped(int id) => fields.Any(f => f.First <= id && id <= f.Last);
        int[] stopped = [.. state.CoveredByReads.Where(Stopped)];
        int[] changed = [.. Enumerable.Range(0, state.Targets.Length).Where(i => state.Reads[i].Values.Any(fields.Contains) || state.Placed[i].Any(p => stopped.Contains(p.Id)))];
        foreach (Dictionary<SyntaxNode, FieldMutants> reads in state.Reads)
        {
            foreach (SyntaxNode read in reads.Where(r => fields.Contains(r.Value)).Select(r => r.Key).ToArray())
            {
                reads.Remove(read);
            }
        }

        state.CoveredByReads.ExceptWith(stopped);
        foreach (int id in stopped)
        {
            result.Mutants[id - state.FirstMutantId].CoveredByReads = false;
        }

        PlaceAgain(result, changed.Contains, cancellationToken);
        return true;
    }

    /// <summary>
    /// Mutates the emitted assembly in IL and adds its mutants after the source ones. A failure to rewrite keeps the
    /// assembly as emitted (with its source mutants) and becomes a warning.
    /// </summary>
    private static (byte[] Assembly, byte[] Pdb) MutateIl(CSharpMutationResult result, byte[] assembly, byte[] pdb, CancellationToken cancellationToken)
    {
        IlState state = result.Il;
        state.Done = true;
        var trees = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
        foreach (SyntaxTree tree in result.Compilation.SyntaxTrees)
        {
            trees.TryAdd(tree.FilePath, tree);
        }

        bool IsFromGenerator(SyntaxTree tree) => IsGeneratorOutput(tree, state.GeneratorOutput);
        var request = new IlRewriteRequest
        {
            Mode = state.Mode,
            FirstId = state.FirstMutantId + state.Mutants.Count,
            Trees = trees,
            IsGenerated = tree => IsFromGenerator(tree) || FileFilter.IsGenerated(tree, cancellationToken),
            // A file mutated in source is never mutated again in IL: its IL holds the source mutants' switches.
            IsIncluded = (tree, path) => !state.SourceMutated.Contains(tree.FilePath)
                && state.Files.IncludesPath(path) && (IsFromGenerator(tree) || !path.StartsWith("../", StringComparison.Ordinal)),
            ReportPath = tree => ReportPath(tree, state.Files, state.GeneratorOutput),
            Enabled = MutatorSelection.For(state.Filter),
            ReferenceDirectories = [.. result.Compilation.References
                .OfType<PortableExecutableReference>()
                .Select(r => Path.GetDirectoryName(r.FilePath))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)],
        };

        try
        {
            IlRewriteResult rewritten = IlMutationEngine.Rewrite(assembly, pdb, request, cancellationToken);
            state.Mutants.AddRange(rewritten.Mutants);
            (result.SourceTexts, result.Warnings) = (rewritten.SourceTexts, rewritten.Warnings);
            return (rewritten.Assembly, rewritten.Pdb);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Warnings = [$"IL mutation failed, so only source mutants are tested: {exception.GetType().Name}: {exception.Message}"];
            return (assembly, pdb);
        }
    }

    private static bool IsGeneratorOutput(SyntaxTree tree, IReadOnlySet<string>? generatorOutput) =>
        generatorOutput?.Contains(tree.FilePath) ?? !Path.IsPathFullyQualified(tree.FilePath);

    /// <summary>A tree's path in reports; for a generator's, <c>generated/&lt;generator assembly>/&lt;generator type>/&lt;hint name></c>, wherever the load put it.</summary>
    private static string ReportPath(SyntaxTree tree, FileFilter files, IReadOnlySet<string>? generatorOutput)
    {
        if (!IsGeneratorOutput(tree, generatorOutput))
        {
            return files.RelativePath(tree);
        }

        string[] parts = tree.FilePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return "generated/" + string.Join('/', parts[Math.Max(0, parts.Length - 3)..]);
    }

    /// <summary>
    /// The reads of static fields to record, per tree, by their node. The ids of the fields' mutants are added to
    /// <paramref name="coveredByReads"/>.
    /// </summary>
    private static Dictionary<SyntaxNode, FieldMutants>[] FindReads(
        CSharpCompilation compilation,
        SyntaxTree[] trees,
        RazorDocument?[] razor,
        List<(int Id, GeneratedMutation Mutation)>[] placed,
        HashSet<int> coveredByReads,
        CancellationToken cancellationToken)
    {
        var treeIndex = new Dictionary<SyntaxTree, int>();
        for (int i = 0; i < trees.Length; i++)
        {
            if (razor[i] is null)
            {
                treeIndex[trees[i]] = i;
            }
        }

        var reads = trees.Select(_ => new Dictionary<SyntaxNode, FieldMutants>()).ToArray();
        IEnumerable<IGrouping<VariableDeclaratorSyntax, int>> fields = placed.SelectMany(p => p)
            .Select(p => (p.Id, p.Mutation.Shape, Field: StaticFieldReads.InitializedField(p.Mutation.Mutated)))
            .Where(p => p.Field is not null)
            .GroupBy(p => p.Field!, p => p.Shape == MutationShape.Replace ? p.Id : 0);
        foreach (IGrouping<VariableDeclaratorSyntax, int> field in fields)
        {
            // A mutant placed in another way than by a switch records its own coverage.
            if (field.Contains(0) || StaticFieldReads.Find(field.Key, compilation, treeIndex.ContainsKey, cancellationToken) is not { } found)
            {
                continue;
            }

            coveredByReads.UnionWith(field);
            foreach (ExpressionSyntax read in found)
            {
                reads[treeIndex[read.SyntaxTree]].Add(read, new FieldMutants(field.Min(), field.Max()));
            }
        }

        return reads;
    }

    private static SyntaxTree PlaceTree(SyntaxTree tree, List<(int Id, GeneratedMutation Mutation)> mutations,
        Dictionary<SyntaxNode, FieldMutants> reads, HashSet<int> coveredByReads, CancellationToken cancellationToken)
    {
        var sites = new Dictionary<SyntaxNode, List<PlacedMutation>>();
        void Add(SyntaxNode site, PlacedMutation placed)
        {
            if (!sites.TryGetValue(site, out List<PlacedMutation>? list))
            {
                sites[site] = list = [];
            }

            list.Add(placed);
        }

        foreach (var (id, mutation) in mutations)
        {
            Add(mutation.Site, new PlacedMutation(id, mutation.SiteReplacement, mutation.Shape, coveredByReads.Contains(id)));
            foreach (SyntaxNode statement in mutation.AlsoRemoved ?? [])
            {
                Add(statement, new PlacedMutation(id, SyntaxFactory.Block()));
            }
        }

        SyntaxNode root = MutantPlacer.Place(tree.GetRoot(cancellationToken), sites, reads);
        return tree.WithRootAndOptions(root, tree.Options);
    }

    /// <summary>Errors that report a broken flow (an unassigned variable, field or out parameter).</summary>
    private static readonly HashSet<string> s_flowDiagnostics = ["CS0165", "CS0170", "CS0171", "CS0177", "CS0188"];

    /// <summary>
    /// Finds the mutants responsible for a compile error in a placed tree. <paramref name="isolate"/> compiles a
    /// member with fewer mutants and returns those that make it fail.
    /// </summary>
    internal static int[] Attribute(Diagnostic diagnostic, SyntaxNode root, Func<int[], int[]> isolate)
    {
        SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);

        // A read of an unassigned variable or a return without one is reported where the flow ends, often inside
        // an unrelated mutant. Any other error in a mutant is its own.
        if (!s_flowDiagnostics.Contains(diagnostic.Id) && MutantsAround(node) is { Length: > 0 } mutants)
        {
            return mutants;
        }

        if (MemberOf(node) is not { } member)
        {
            return [];
        }

        // The mutants of the member that make it fail, or all of them when none does.
        int[] all = [.. member.GetAnnotatedNodes(MutantPlacer.SiteAnnotationKind)
            .SelectMany(n => n.GetAnnotations(MutantPlacer.SiteAnnotationKind))
            .SelectMany(a => MutantPlacer.ParseIds(a.Data!))];
        int[] failing = isolate(all);
        return failing.Length > 0 ? failing : all;
    }

    /// <summary>The mutants whose code holds <paramref name="node"/>, none for the project's own code.</summary>
    private static int[] MutantsAround(SyntaxNode node) =>
        node.AncestorsAndSelf().SelectMany(n => n.GetAnnotations(MutantPlacer.BranchAnnotationKind)).SingleOrDefault() is { } branch
            ? [.. MutantPlacer.ParseIds(branch.Data!)]
            : [];

    /// <summary>
    /// The mutants among <paramref name="ids"/> that make their member fail to compile. They are placed one after another, and
    /// one that makes the member fail is taken out again: two mutants that are never active at once can still break the
    /// compiler's flow analysis together ("if (true)" and an emptied "{ return; }" leave a variable unassigned).
    /// </summary>
    /// <remarks>
    /// <paramref name="fails"/> compiles the member with some of the mutants, which takes up to a second in a large file. More
    /// mutants never repair an error, so the next one to take out is found by halving, not by trying each.
    /// </remarks>
    internal static int[] Failing(int[] ids, Func<IReadOnlyCollection<int>, bool> fails)
    {
        var failing = new List<int>();
        var kept = new List<int>();
        int[] left = [.. ids.Distinct().Order()];
        while (left.Length > 0 && fails([.. kept, .. left]))
        {
            // The first that fails is after the mutants known to pass, and not after the end of those known to fail.
            int pass = 0;
            int fail = left.Length;
            while (fail - pass > 1)
            {
                int middle = (pass + fail) / 2;
                if (fails([.. kept, .. left[..middle]]))
                {
                    fail = middle;
                }
                else
                {
                    pass = middle;
                }
            }

            kept.AddRange(left[..pass]);
            failing.Add(left[pass]);
            left = left[fail..];
        }

        return [.. failing];
    }

    /// <summary>Whether the member that holds <paramref name="ids"/> has compile errors when only they are placed.</summary>
    private static bool MemberFails(CSharpMutationResult result, int treeIndex, IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
    {
        RollbackState state = result.State;
        HashSet<int> wanted = [.. ids];
        SyntaxTree single = PlaceTree(state.AllTrees[state.Targets[treeIndex]], [.. state.Placed[treeIndex].Where(p => wanted.Contains(p.Id))], [], state.CoveredByReads, cancellationToken);
        SemanticModel model = result.Compilation.ReplaceSyntaxTree(state.PlacedTrees[treeIndex], single).GetSemanticModel(single);
        SyntaxNode[] sites = [.. single.GetRoot(cancellationToken).GetAnnotatedNodes(MutantPlacer.SiteAnnotationKind)];
        MemberDeclarationSyntax member = MemberOf(sites[0])!;
        return model.GetDiagnostics(member.FullSpan, cancellationToken).Any(d => d.Severity == DiagnosticSeverity.Error);
    }

    private static MemberDeclarationSyntax? MemberOf(SyntaxNode node) =>
        node.FirstAncestorOrSelf<MemberDeclarationSyntax>(m => m is not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax);

    private static Mutant CreateMutant(int id, MutantKey key, string relativePath, SyntaxTree tree, RazorDocument? razor, GeneratedMutation mutation, bool needsFreshHost, bool usesThreads)
    {
        var mutant = new Mutant
        {
            Id = id,
            Key = key,
            MutatorId = mutation.MutatorId,
            Description = mutation.Description,
            FilePath = relativePath,
            Location = Locate(tree, razor, mutation),
            OriginalText = OriginalText(razor, mutation),
            ReplacementText = ReplacementText(mutation),
            RunsOncePerProcess = IsInStaticInitialization(mutation.Mutated),
            Status = MutantStatus.Pending,
            NeedsFreshHost = needsFreshHost || LeftoverTasks.Leaves(mutation.MutatorId),
            UsesThreads = usesThreads,
        };
        if (mutation.LeftOut is { } reason)
        {
            mutant.Suppress(reason);
        }

        return mutant;
    }

    /// <summary>Where the mutated code is written: in the tree, or in the <c>.razor</c> file the tree was generated from.</summary>
    private static SourceLocation Locate(SyntaxTree tree, RazorDocument? razor, GeneratedMutation mutation)
    {
        Microsoft.CodeAnalysis.Text.TextSpan span = mutation.RazorSpan ?? mutation.Mutated.Span;
        Microsoft.CodeAnalysis.Text.LinePositionSpan lines = razor is null ? tree.GetLineSpan(span).Span : razor.Text.Lines.GetLinePositionSpan(span);
        return new SourceLocation(lines.Start.Line + 1, lines.Start.Character + 1, lines.End.Line + 1, lines.End.Character + 1, span.Start, span.Length);
    }

    private static string OriginalText(RazorDocument? razor, GeneratedMutation mutation) =>
        razor is not null && mutation.RazorSpan is { } span ? razor.Text.ToString(span) : mutation.Mutated.ToString();

    /// <summary>The replacement as reports show it. Razor's generated calls mean nothing to a reader, so they are never shown.</summary>
    private static string ReplacementText(GeneratedMutation mutation)
    {
        if (mutation.Shown is not null)
        {
            return mutation.Shown;
        }

        if (mutation.RazorSpan is not null)
        {
            if (mutation.MutatorId.StartsWith("blazor.remove-", StringComparison.Ordinal))
            {
                return "@* removed *@";
            }

            if (mutation.MutatorId == "blazor.bind-one-way"
                || mutation.Replacement.DescendantTokens().Any(t => t.ValueText.StartsWith("__builder", StringComparison.Ordinal)))
            {
                return $"@* {mutation.Description} *@";
            }
        }

        return mutation.Replacement.NormalizeWhitespace().ToString();
    }

    /// <summary>
    /// True for code that runs once per process: a static constructor's body, or the initializer of a static
    /// field or property. A lambda or local function inside it runs on every call, so it does not count.
    /// </summary>
    internal static bool IsInStaticInitialization(SyntaxNode node) =>
        node.Ancestors().First(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax) switch
        {
            ConstructorDeclarationSyntax constructor => constructor.Modifiers.Any(SyntaxKind.StaticKeyword),
            FieldDeclarationSyntax field => field.Modifiers.Any(SyntaxKind.StaticKeyword),
            PropertyDeclarationSyntax property => property.Initializer?.Contains(node) == true && property.Modifiers.Any(SyntaxKind.StaticKeyword),
            MethodDeclarationSyntax method => IsModuleInitializer(method),
            _ => false,
        };

    /// <summary>
    /// True for a <c>[ModuleInitializer]</c> method, which the runtime calls once when the assembly loads. Matched by
    /// name, as the attribute is written (<c>ModuleInitializer</c>, <c>ModuleInitializerAttribute</c> or qualified).
    /// </summary>
    private static bool IsModuleInitializer(MethodDeclarationSyntax method) =>
        method.AttributeLists.SelectMany(list => list.Attributes).Any(attribute =>
        {
            string name = attribute.Name is QualifiedNameSyntax qualified ? qualified.Right.Identifier.ValueText
                : attribute.Name is AliasQualifiedNameSyntax alias ? alias.Name.Identifier.ValueText
                : attribute.Name.ToString();
            return name is "ModuleInitializer" or "ModuleInitializerAttribute";
        });

    private static IEnumerable<SyntaxTree> RuntimeTrees(CSharpParseOptions? parseOptions, int mutantCount, bool propertyMutants)
    {
        yield return CSharpSyntaxTree.ParseText(s_runtimeSource.Value, parseOptions, RuntimePath, System.Text.Encoding.UTF8);
        if (propertyMutants)
        {
            yield return CSharpSyntaxTree.ParseText(s_propertyRuntimeSource.Value, parseOptions, PropertyRuntimePath, System.Text.Encoding.UTF8);
        }

        string count = $$"""
            // <auto-generated/>
            namespace MutateNet.Runtime
            {
                internal static partial class MutantControl
                {
                    // A property, not a constant, so the IL rewrite can count the mutants it adds.
                    public static int MutantCount { get { return {{mutantCount}}; } }
                }
            }
            """;
        yield return CSharpSyntaxTree.ParseText(count, parseOptions, RuntimeCountPath, System.Text.Encoding.UTF8);
    }

    /// <summary>Warnings must not fail the mutated build: placed code can add unreachable-code and similar warnings.</summary>
    private static CSharpCompilationOptions RelaxDiagnostics(CSharpCompilationOptions options)
    {
        ImmutableDictionary<string, ReportDiagnostic> specific = options.SpecificDiagnosticOptions
            .Where(kv => kv.Value == ReportDiagnostic.Error)
            .Aggregate(options.SpecificDiagnosticOptions, (map, kv) => map.SetItem(kv.Key, ReportDiagnostic.Warn));
        CSharpCompilationOptions relaxed = options
            .WithGeneralDiagnosticOption(ReportDiagnostic.Default)
            .WithSpecificDiagnosticOptions(specific);
        if (relaxed.CryptoKeyFile is not null && relaxed.StrongNameProvider is null)
        {
            relaxed = relaxed.WithStrongNameProvider(new DesktopStrongNameProvider());
        }

        return relaxed;
    }

    private static string LoadRuntimeSource(string resourceName)
    {
        using Stream stream = typeof(MutationEngine).Assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return RuntimeHeader + reader.ReadToEnd().Replace("namespace MutateNet.Runtime.Source", "namespace MutateNet.Runtime", StringComparison.Ordinal);
    }
}
