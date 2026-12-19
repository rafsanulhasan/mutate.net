using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using MutateNet.Core;
using MutateNet.CSharp.Mutators;
using MutateNet.CSharp.Placement;

namespace MutateNet.CSharp;

/// <summary>Options for mutating one compilation.</summary>
public sealed class CSharpMutationOptions
{
    /// <summary>The project directory; file paths in mutants and globs are relative to it.</summary>
    public string? ProjectDirectory { get; init; }

    /// <summary>Which files and mutators take part.</summary>
    public MutationFilter Filter { get; init; } = MutationFilter.All;

    /// <summary>How many times compile errors may be rolled back before giving up.</summary>
    public int MaxRollbackRounds { get; init; } = 4;
}

/// <summary>The mutated compilation and every mutant in it.</summary>
public sealed class CSharpMutationResult
{
    /// <summary>The compilation with every surviving mutant placed and the runtime switch added.</summary>
    public required CSharpCompilation Compilation { get; init; }

    /// <summary>All mutants in id order, including ignored and compile-error ones.</summary>
    public required IReadOnlyList<Mutant> Mutants { get; init; }

    /// <summary>Compile errors that could not be attributed to a mutant.</summary>
    public required IReadOnlyList<Diagnostic> UnresolvedErrors { get; init; }

    /// <summary>How many rollback rounds ran (0 when every mutant compiled first time).</summary>
    public required int RollbackRounds { get; init; }
}

/// <summary>
/// Turns a compilation into one mutated compilation: generate mutants per tree in parallel, give them ids,
/// place them as schemata, check the placed trees and roll back only the mutants that do not compile.
/// </summary>
public static class MutationEngine
{
    private const string RuntimeResourceName = "MutateNet.Runtime.MutantControl.cs";
    private const string RuntimePath = "MutateNet.Runtime/MutantControl.g.cs";
    private const string RuntimeCountPath = "MutateNet.Runtime/MutantControl.Count.g.cs";

    private static readonly Lazy<string> s_runtimeSource = new(LoadRuntimeSource);

    /// <summary>Every mutator id the engine knows.</summary>
    public static IReadOnlyList<MutatorDescriptor> Mutators => MutatorCatalog.Default.Descriptors;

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
        int[] targets = [.. Enumerable.Range(0, allTrees.Length)
            .Where(i => fileFilter.Includes(allTrees[i], cancellationToken))
            .OrderBy(i => allTrees[i].FilePath, StringComparer.Ordinal)];

        // 1. Generate, in parallel, one task per file.
        var perTree = new List<GeneratedMutation>[targets.Length];
        var keys = new MutantKey[targets.Length][];
        using (timings.Measure("generate"))
        {
            Func<string, bool> enabled = id => !options.Filter.ExcludeMutators.Any(p => MutatorPattern.Matches(p, id));
            Parallel.For(0, targets.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
            {
                SyntaxTree tree = allTrees[targets[i]];
                SemanticModel model = compilation.GetSemanticModel(tree);
                perTree[i] = MutantGenerator.Generate(tree, model, MutatorCatalog.Default, enabled, cancellationToken);
                keys[i] = MutantKeys.Compute(fileFilter.RelativePath(tree), perTree[i]);
            });
        }

        // 2. Ids are assigned in file-path then source order, so they are deterministic.
        var mutants = new List<Mutant>();
        var placed = new List<(int Id, GeneratedMutation Mutation)>[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            SyntaxTree tree = allTrees[targets[i]];
            string relativePath = fileFilter.RelativePath(tree);
            placed[i] = new(perTree[i].Count);
            for (int j = 0; j < perTree[i].Count; j++)
            {
                GeneratedMutation mutation = perTree[i][j];
                int id = mutants.Count + 1;
                Mutant mutant = CreateMutant(id, keys[i][j], relativePath, tree, mutation);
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
            .AddSyntaxTrees(RuntimeTrees(parseOptions, mutants.Count))
            .WithOptions(RelaxDiagnostics(compilation.Options));

        // 4. Check placed trees and roll back mutants that do not compile.
        int rounds = 0;
        var unresolved = new List<Diagnostic>();
        using (timings.Measure("check"))
        {
            while (true)
            {
                unresolved.Clear();
                var toDrop = new ConcurrentDictionary<int, string>();
                var errors = new ConcurrentBag<Diagnostic>();
                Parallel.For(0, targets.Length, new ParallelOptions { CancellationToken = cancellationToken }, i =>
                {
                    if (placedTrees[i] is not { } tree)
                    {
                        return;
                    }

                    SemanticModel model = mutated.GetSemanticModel(tree);
                    foreach (Diagnostic diagnostic in model.GetDiagnostics(cancellationToken: cancellationToken))
                    {
                        if (diagnostic.Severity != DiagnosticSeverity.Error)
                        {
                            continue;
                        }

                        IReadOnlyCollection<int> culprits = Attribute(diagnostic, tree.GetRoot(cancellationToken));
                        if (culprits.Count == 0)
                        {
                            errors.Add(diagnostic);
                        }

                        foreach (int id in culprits)
                        {
                            toDrop.TryAdd(id, $"{diagnostic.Id}: {diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
                        }
                    }
                });

                unresolved.AddRange(errors);
                if (toDrop.IsEmpty || rounds >= options.MaxRollbackRounds)
                {
                    break;
                }

                rounds++;
                foreach (var (id, reason) in toDrop)
                {
                    excluded.Add(id);
                    Mutant mutant = mutants[id - 1];
                    mutant.Status = MutantStatus.CompileError;
                    mutant.StatusReason = reason;
                }

                for (int i = 0; i < targets.Length; i++)
                {
                    if (placedTrees[i] is { } oldTree && placed[i].Any(p => toDrop.ContainsKey(p.Id)))
                    {
                        SyntaxTree newTree = PlaceTree(allTrees[targets[i]], placed[i], excluded, cancellationToken) ?? allTrees[targets[i]];
                        mutated = mutated.ReplaceSyntaxTree(oldTree, newTree);
                        placedTrees[i] = newTree;
                    }
                }
            }
        }

        return new CSharpMutationResult
        {
            Compilation = mutated,
            Mutants = mutants,
            UnresolvedErrors = unresolved,
            RollbackRounds = rounds,
        };
    }

    /// <summary>Emits a mutated compilation to the given streams.</summary>
    public static EmitResult Emit(CSharpCompilation compilation, Stream peStream, Stream? pdbStream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        var emitOptions = new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb);
        return compilation.Emit(peStream, pdbStream, options: emitOptions, cancellationToken: cancellationToken);
    }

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

            list.Add(new PlacedMutation(id, mutation.SiteReplacement));
        }

        if (sites.Count == 0)
        {
            return null;
        }

        SyntaxNode root = MutantPlacer.Place(tree.GetRoot(cancellationToken), sites);
        return tree.WithRootAndOptions(root, tree.Options);
    }

    /// <summary>Finds the mutants responsible for a compile error in a placed tree.</summary>
    private static IReadOnlyCollection<int> Attribute(Diagnostic diagnostic, SyntaxNode root)
    {
        if (!diagnostic.Location.IsInSource || !root.FullSpan.Contains(diagnostic.Location.SourceSpan))
        {
            return [];
        }

        SyntaxNode node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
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

        // Errors reported away from the mutated code (a method that no longer returns on every path, say):
        // drop every mutant in the enclosing member.
        SyntaxNode? member = node.AncestorsAndSelf().FirstOrDefault(n =>
            n is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax);
        if (member is null)
        {
            return [];
        }

        return [.. member.GetAnnotatedNodes(MutantPlacer.SiteAnnotationKind)
            .SelectMany(n => n.GetAnnotations(MutantPlacer.SiteAnnotationKind))
            .SelectMany(a => MutantPlacer.ParseIds(a.Data))];
    }

    private static Mutant CreateMutant(int id, MutantKey key, string relativePath, SyntaxTree tree, GeneratedMutation mutation)
    {
        FileLinePositionSpan lines = tree.GetLineSpan(mutation.Mutated.Span);
        return new Mutant
        {
            Id = id,
            Key = key,
            MutatorId = mutation.MutatorId,
            Description = mutation.Description,
            FilePath = relativePath,
            Location = new SourceLocation(
                lines.StartLinePosition.Line + 1,
                lines.StartLinePosition.Character + 1,
                lines.EndLinePosition.Line + 1,
                lines.EndLinePosition.Character + 1,
                mutation.Mutated.Span.Start,
                mutation.Mutated.Span.Length),
            OriginalText = mutation.Mutated.ToString(),
            ReplacementText = mutation.Replacement.NormalizeWhitespace(elasticTrivia: true).ToString(),
        };
    }

    private static IEnumerable<SyntaxTree> RuntimeTrees(CSharpParseOptions parseOptions, int mutantCount)
    {
        yield return CSharpSyntaxTree.ParseText(s_runtimeSource.Value, parseOptions, RuntimePath, System.Text.Encoding.UTF8);
        string count = $$"""
            // <auto-generated/>
            namespace MutateNet.Runtime
            {
                internal static partial class MutantControl
                {
                    public const int MutantCount = {{mutantCount}};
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

    private static string LoadRuntimeSource()
    {
        using Stream stream = typeof(MutationEngine).Assembly.GetManifestResourceStream(RuntimeResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {RuntimeResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
