using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using MutateNet.Core;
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
    SyntaxTree?[] PlacedTrees,
    HashSet<int> Excluded,
    int MaxRounds,
    int FirstMutantId = 1);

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

        var fileFilter = new FileFilter(options.ProjectDirectory, options.Filter);
        SyntaxTree[] allTrees = [.. compilation.SyntaxTrees];

        // Razor compiles a .razor file to a generated tree that maps back to it: those trees stand for the .razor files.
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
            _ = compilation.SourceModule.ReferencedAssemblySymbols;
        }

        // 1. Generate, in parallel, one task per file.
        var perTree = new List<GeneratedMutation>[targets.Length];
        var keys = new MutantKey[targets.Length][];
        var equivalent = new List<FilteredMutation>?[targets.Length];
        using (timings.Measure("generate"))
        {
            Func<string, bool> enabled = MutatorSelection.For(options.Filter);
            Func<string, bool> filterEnabled = id => !options.Filter.DisabledEquivalentFilters.Any(p => MutatorPattern.Matches(p, id));
            Parallel.For(0, targets.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
            {
                SyntaxTree tree = allTrees[targets[i]];
                SemanticModel model = compilation.GetSemanticModel(tree);
                equivalent[i] = options.Filter.KeepEquivalent ? null : [];
                perTree[i] = MutantGenerator.Generate(tree, model, MutatorCatalog.Default, enabled, cancellationToken, equivalent[i], filterEnabled, razor[i]);
                keys[i] = MutantKeys.Compute(relativePaths[i], perTree[i]);
            });
        }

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
                    mutation.Replacement.NormalizeWhitespace(elasticTrivia: true).ToString()));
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
                GeneratedMutation mutation = perTree[i][j];
                int id = options.FirstMutantId + mutants.Count;
                Mutant mutant = CreateMutant(id, keys[i][j], relativePaths[i], tree, razor[i], mutation);
                mutants.Add(mutant);
                if (mutation.Suppressed)
                {
                    mutant.Status = MutantStatus.Ignored;
                    mutant.StatusReason = "Disabled by a mutate-disable-next-line comment.";
                }
                else
                {
                    placed[i].Add((id, mutation));
                }
            }
        }

        // 3. Place mutants as schemata and add the runtime switch.
        var excluded = new HashSet<int>();
        var placedTrees = new SyntaxTree?[targets.Length];
        using (timings.Measure("place"))
        {
            Parallel.For(0, targets.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
                placedTrees[i] = PlaceTree(allTrees[targets[i]], placed[i], excluded, cancellationToken));
        }

        SyntaxTree[] newTrees = [.. allTrees];
        for (int i = 0; i < targets.Length; i++)
        {
            if (placedTrees[i] is { } placedTree)
            {
                newTrees[targets[i]] = placedTree;
            }
        }

        var parseOptions = (CSharpParseOptions?)allTrees.FirstOrDefault()?.Options ?? CSharpParseOptions.Default;
        CSharpCompilation mutated = compilation
            .RemoveAllSyntaxTrees()
            .AddSyntaxTrees(newTrees)
            .AddSyntaxTrees(RuntimeTrees(parseOptions, options.FirstMutantId - 1 + mutants.Count, mutants.Any(m => m.MutatorId.StartsWith("property.", StringComparison.Ordinal))))
            .WithOptions(RelaxDiagnostics(compilation.Options).WithAllowUnsafe(true));

        return new CSharpMutationResult
        {
            Compilation = mutated,
            Mutants = mutants,
            EquivalentMutants = equivalentMutants,
            UnresolvedErrors = [],
            RollbackRounds = 0,
            State = new RollbackState(allTrees, targets, placed, placedTrees, excluded, options.MaxRollbackRounds, options.FirstMutantId),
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

                result.UnresolvedErrors = [];
                return new CSharpEmitOutcome(true, []);
            }

            var toDrop = new Dictionary<int, string>();
            var unresolved = new List<Diagnostic>();
            var placedIndex = new Dictionary<SyntaxTree, int>();
            for (int i = 0; i < state.PlacedTrees.Length; i++)
            {
                if (state.PlacedTrees[i] is { } tree)
                {
                    placedIndex[tree] = i;
                }
            }

            foreach (Diagnostic diagnostic in emit.Diagnostics)
            {
                if (diagnostic.Severity != DiagnosticSeverity.Error)
                {
                    continue;
                }

                int[] culprits = diagnostic.Location.SourceTree is { } errorTree && placedIndex.TryGetValue(errorTree, out int treeIndex)
                    ? Attribute(diagnostic, errorTree.GetRoot(cancellationToken), (_, ids) => FailingAlone(result, treeIndex, ids, cancellationToken))
                    : [];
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
                result.UnresolvedErrors = unresolved.Count > 0 ? unresolved : [.. emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)];
                return new CSharpEmitOutcome(false, result.UnresolvedErrors);
            }

            result.RollbackRounds++;
            foreach (var (id, reason) in toDrop)
            {
                state.Excluded.Add(id);
                Mutant mutant = result.Mutants[id - state.FirstMutantId];
                mutant.Status = MutantStatus.CompileError;
                mutant.StatusReason = reason;
            }

            CSharpCompilation compilation = result.Compilation;
            for (int i = 0; i < state.Targets.Length; i++)
            {
                if (state.PlacedTrees[i] is { } oldTree && state.Placed[i].Any(p => toDrop.ContainsKey(p.Id)))
                {
                    SyntaxTree original = state.AllTrees[state.Targets[i]];
                    SyntaxTree newTree = PlaceTree(original, state.Placed[i], state.Excluded, cancellationToken) ?? original;
                    compilation = compilation.ReplaceSyntaxTree(oldTree, newTree);
                    state.PlacedTrees[i] = newTree;
                }
            }

            result.Compilation = compilation;
        }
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
            if (!string.IsNullOrEmpty(tree.FilePath) && !IsRuntimeTree(tree))
            {
                trees.TryAdd(tree.FilePath, tree);
            }
        }

        bool IsGeneratorOutput(SyntaxTree tree) =>
            state.GeneratorOutput?.Contains(tree.FilePath) ?? !Path.IsPathFullyQualified(tree.FilePath);

        string ReportPath(SyntaxTree tree)
        {
            if (!IsGeneratorOutput(tree))
            {
                return state.Files.RelativePath(tree);
            }

            // <generator assembly>/<generator type>/<hint name>, wherever the load put it.
            string[] parts = tree.FilePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            return "generated/" + string.Join('/', parts[Math.Max(0, parts.Length - 3)..]);
        }

        var request = new IlRewriteRequest
        {
            Mode = state.Mode,
            FirstId = state.FirstMutantId + state.Mutants.Count,
            Trees = trees,
            IsGenerated = tree => IsGeneratorOutput(tree) || FileFilter.IsGenerated(tree, cancellationToken),
            // A file mutated in source is never mutated again in IL: its IL holds the source mutants' switches.
            IsIncluded = (tree, path) => !state.SourceMutated.Contains(tree.FilePath)
                && state.Files.IncludesPath(path) && (IsGeneratorOutput(tree) || !path.StartsWith("../", StringComparison.Ordinal)),
            ReportPath = ReportPath,
            Enabled = MutatorSelection.For(state.Filter),
            ReferenceDirectories = [.. result.Compilation.References
                .OfType<PortableExecutableReference>()
                .Select(r => Path.GetDirectoryName(r.FilePath))
                .OfType<string>()
                .Where(d => d.Length > 0)
                .Distinct(StringComparer.Ordinal)],
        };

        try
        {
            IlRewriteResult rewritten = IlMutationEngine.Rewrite(assembly, pdb, request, cancellationToken);
            state.Mutants.AddRange(rewritten.Mutants);
            result.SourceTexts = rewritten.SourceTexts;
            result.Warnings = rewritten.Warnings;
            return (rewritten.Assembly, rewritten.Pdb);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result.Warnings = [$"IL mutation failed, so only source mutants are tested: {exception.GetType().Name}: {exception.Message}"];
            return (assembly, pdb);
        }
    }

    private static bool IsRuntimeTree(SyntaxTree tree) => tree.FilePath is RuntimePath or RuntimeCountPath or PropertyRuntimePath;

    private static SyntaxTree? PlaceTree(SyntaxTree tree, List<(int Id, GeneratedMutation Mutation)> mutations, HashSet<int> excluded, CancellationToken cancellationToken)
    {
        var sites = new Dictionary<SyntaxNode, List<PlacedMutation>>();
        foreach (var (id, mutation) in mutations)
        {
            if (excluded.Contains(id))
            {
                continue;
            }

            if (!sites.TryGetValue(mutation.Site, out List<PlacedMutation>? list))
            {
                sites[mutation.Site] = list = [];
            }

            list.Add(new PlacedMutation(id, mutation.SiteReplacement, mutation.Shape));
        }

        if (sites.Count == 0)
        {
            return null;
        }

        SyntaxNode root = MutantPlacer.Place(tree.GetRoot(cancellationToken), sites);
        return tree.WithRootAndOptions(root, tree.Options);
    }

    /// <summary>Errors that report a broken flow (unassigned variable or out parameter, missing return, fall-through).</summary>
    private static readonly HashSet<string> s_flowDiagnostics = ["CS0161", "CS0163", "CS0165", "CS0170", "CS0171", "CS0177", "CS0188"];

    /// <summary>
    /// Finds the mutants responsible for a compile error in a placed tree. <paramref name="isolate"/> compiles a
    /// member's mutants one at a time and returns those that fail on their own.
    /// </summary>
    private static int[] Attribute(Diagnostic diagnostic, SyntaxNode root, Func<SyntaxNode, int[], int[]> isolate)
    {
        if (!diagnostic.Location.IsInSource || !root.FullSpan.Contains(diagnostic.Location.SourceSpan))
        {
            return [];
        }

        SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        SyntaxNode? member = node.AncestorsAndSelf().FirstOrDefault(n =>
            n is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax);
        int[] InMember() => member is null
            ? []
            : [.. member.GetAnnotatedNodes(MutantPlacer.SiteAnnotationKind)
                .SelectMany(n => n.GetAnnotations(MutantPlacer.SiteAnnotationKind))
                .SelectMany(a => MutantPlacer.ParseIds(a.Data))
                .Distinct()];

        if (s_flowDiagnostics.Contains(diagnostic.Id) && member is not null)
        {
            // A read of an unassigned variable or a missing return is reported where the flow ends, often inside
            // an unrelated mutant: find the mutants that break the flow by compiling each one alone.
            int[] culprits = isolate(member, InMember());
            if (culprits.Length > 0)
            {
                return culprits;
            }
        }

        foreach (SyntaxNode ancestor in node.AncestorsAndSelf())
        {
            if (ancestor.GetAnnotations(MutantPlacer.BranchAnnotationKind).FirstOrDefault() is { } branch)
            {
                return [.. MutantPlacer.ParseIds(branch.Data)];
            }

            if (ancestor.GetAnnotations(MutantPlacer.SiteAnnotationKind).FirstOrDefault() is { } site)
            {
                return [.. MutantPlacer.ParseIds(site.Data)];
            }
        }

        // Reported away from any mutated code: the mutants of the enclosing member that fail on their own, or
        // all of them when none does.
        if (member is null)
        {
            return [];
        }

        int[] all = InMember();
        int[] alone = isolate(member, all);
        return alone.Length > 0 ? alone : all;
    }

    /// <summary>
    /// The mutants among <paramref name="ids"/> whose member fails to compile when each is the only one placed. When
    /// none does, but the others still fail together (two mutants that are never active at once can still break the
    /// compiler's flow analysis together: "if (true)" and an emptied "{ return; }" leave a variable unassigned),
    /// they are added one at a time and each one that makes the member fail is returned.
    /// </summary>
    private static int[] FailingAlone(CSharpMutationResult result, int treeIndex, int[] ids, CancellationToken cancellationToken)
    {
        var failing = new List<int>();
        foreach (int id in ids)
        {
            if (MemberFails(result, treeIndex, [id], cancellationToken) == true)
            {
                failing.Add(id);
            }
        }

        if (failing.Count > 0)
        {
            return [.. failing];
        }

        int[] all = [.. ids.Order()];
        if (all.Length < 2 || MemberFails(result, treeIndex, all, cancellationToken) != true)
        {
            return [];
        }

        var kept = new List<int>();
        foreach (int id in all)
        {
            kept.Add(id);
            if (MemberFails(result, treeIndex, kept, cancellationToken) == true)
            {
                kept.RemoveAt(kept.Count - 1);
                failing.Add(id);
            }
        }

        return [.. failing];
    }

    /// <summary>
    /// Whether the member that holds <paramref name="ids"/> has compile errors when only they are placed, or null when
    /// they cannot be placed alone.
    /// </summary>
    private static bool? MemberFails(CSharpMutationResult result, int treeIndex, IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
    {
        RollbackState state = result.State;
        SyntaxTree original = state.AllTrees[state.Targets[treeIndex]];
        SyntaxTree placedTree = state.PlacedTrees[treeIndex]!;
        List<(int Id, GeneratedMutation Mutation)> only = [.. state.Placed[treeIndex].Where(p => ids.Contains(p.Id))];
        if (only.Count == 0 || PlaceTree(original, only, [], cancellationToken) is not { } single)
        {
            return null;
        }

        SemanticModel model = result.Compilation.ReplaceSyntaxTree(placedTree, single).GetSemanticModel(single);
        SyntaxNode? site = single.GetRoot(cancellationToken).GetAnnotatedNodes(MutantPlacer.SiteAnnotationKind).FirstOrDefault();
        SyntaxNode? member = site?.AncestorsAndSelf().FirstOrDefault(n =>
            n is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax);
        return member is not null
            && model.GetDiagnostics(member.FullSpan, cancellationToken).Any(d => d.Severity == DiagnosticSeverity.Error);
    }

    private static Mutant CreateMutant(int id, MutantKey key, string relativePath, SyntaxTree tree, RazorDocument? razor, GeneratedMutation mutation) =>
        new()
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
        };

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

        return mutation.Replacement.NormalizeWhitespace(elasticTrivia: true).ToString();
    }

    /// <summary>
    /// True for code that runs once per process: a static constructor's body, or the initializer of a static
    /// field or property. A lambda or local function inside it runs on every call, so it does not count.
    /// </summary>
    internal static bool IsInStaticInitialization(SyntaxNode node)
    {
        for (SyntaxNode? current = node.Parent, child = node; current is not null; child = current, current = current.Parent)
        {
            switch (current)
            {
                case AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax:
                    return false;
                case ConstructorDeclarationSyntax constructor:
                    return constructor.Modifiers.Any(SyntaxKind.StaticKeyword);
                case FieldDeclarationSyntax field:
                    return field.Modifiers.Any(SyntaxKind.StaticKeyword);
                case PropertyDeclarationSyntax property:
                    return child == property.Initializer && property.Modifiers.Any(SyntaxKind.StaticKeyword);
                case MethodDeclarationSyntax method:
                    return IsModuleInitializer(method);
                case MemberDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }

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

    private static IEnumerable<SyntaxTree> RuntimeTrees(CSharpParseOptions parseOptions, int mutantCount, bool propertyMutants)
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
        using Stream stream = typeof(MutationEngine).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"The embedded resource {resourceName} is missing.");
        using var reader = new StreamReader(stream);
        return RuntimeHeader + reader.ReadToEnd().Replace("namespace MutateNet.Runtime.Source", "namespace MutateNet.Runtime", StringComparison.Ordinal);
    }
}
