using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using MutateNet.Core;

namespace MutateNet.CSharp.Il;

/// <summary>What the IL rewrite needs besides the assembly.</summary>
internal sealed class IlRewriteRequest
{
    /// <summary>Which methods are mutated.</summary>
    public required IlMutationMode Mode { get; init; }

    /// <summary>The id of the first IL mutant (source mutants come first).</summary>
    public required int FirstId { get; init; }

    /// <summary>The compilation's syntax trees by file path, to map sequence points back to source.</summary>
    public required IReadOnlyDictionary<string, SyntaxTree> Trees { get; init; }

    /// <summary>True for a tree whose code is generated.</summary>
    public required Func<SyntaxTree, bool> IsGenerated { get; init; }

    /// <summary>True for a tree whose methods may be mutated (the file globs), given its report path.</summary>
    public required Func<SyntaxTree, string, bool> IsIncluded { get; init; }

    /// <summary>The tree's path in the report.</summary>
    public required Func<SyntaxTree, string> ReportPath { get; init; }

    /// <summary>Whether a mutator id is enabled.</summary>
    public required Func<string, bool> Enabled { get; init; }

    /// <summary>The folders of the compilation's references, where Mono.Cecil resolves the assemblies it needs.</summary>
    public IReadOnlyList<string> ReferenceDirectories { get; init; } = [];
}

/// <summary>The rewritten assembly and its mutants.</summary>
internal sealed class IlRewriteResult
{
    public required byte[] Assembly { get; init; }

    public required byte[] Pdb { get; init; }

    public required List<Mutant> Mutants { get; init; }

    /// <summary>The text of the generated files that hold IL mutants, by report path.</summary>
    public required Dictionary<string, string> SourceTexts { get; init; }

    public required List<string> Warnings { get; init; }
}

/// <summary>
/// Mutates a compiled assembly in IL, for code with no hand-written source (source-generator output) or, with
/// <see cref="IlMutationMode.All"/>, for all of it. Mutants are placed as schemata, as in source: each mutated
/// instruction becomes <c>if (MutantControl.Is(id1)) mutated1 else if (MutantControl.Is(id2)) mutated2 else original</c>,
/// so one rewritten assembly holds every mutant, and the same runtime switch drives coverage, the hit limit and
/// the active mutant. Each mutant is mapped to a file and line through the PDB's sequence points; instructions under
/// hidden sequence points (compiler plumbing: state machine dispatch, closures' set-up), and code mapped by #line to a
/// file that is not in the compilation (Razor markup), are left alone.
/// </summary>
internal static partial class IlMutationEngine
{
    private const string ControlTypeName = "MutateNet.Runtime.MutantControl";

    /// <summary>
    /// The checksum of the file's path in the name of a file-local type (<c>&lt;Name_g&gt;F1A2...__Type</c>): left out of
    /// keys, since the path of generator output depends on how the project was loaded.
    /// </summary>
    [System.Text.RegularExpressions.GeneratedRegex("(?<=>)F[0-9A-F]{64}__")]
    private static partial System.Text.RegularExpressions.Regex FileLocalChecksum();

    private static string Stable(string name) => name.Contains('>', StringComparison.Ordinal) ? FileLocalChecksum().Replace(name, "F__") : name;

    public static IlRewriteResult Rewrite(byte[] assembly, byte[] pdb, IlRewriteRequest request, CancellationToken cancellationToken)
    {
        using var peIn = new MemoryStream(assembly, writable: false);
        using var pdbIn = new MemoryStream(pdb, writable: false);
        // The references the project compiled against: the tool's own framework is not on disk in a single-file app.
        using var resolver = new DefaultAssemblyResolver();
        foreach (string directory in request.ReferenceDirectories)
        {
            resolver.AddSearchDirectory(directory);
        }
        using ModuleDefinition module = ModuleDefinition.ReadModule(peIn, new ReaderParameters
        {
            ReadingMode = ReadingMode.Immediate,
            InMemory = true,
            ReadSymbols = true,
            SymbolReaderProvider = new PortablePdbReaderProvider(),
            SymbolStream = pdbIn,
            AssemblyResolver = resolver,
        });

        TypeDefinition control = module.GetType(ControlTypeName)
            ?? throw new InvalidOperationException($"{ControlTypeName} is missing from the mutated assembly.");
        MethodDefinition isActive = control.Methods.Single(m => m.Name == "Is" && m.Parameters.Count == 1);
        MethodDefinition countGetter = control.Methods.Single(m => m.Name == "get_MutantCount");

        var mutants = new List<Mutant>();
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        var documents = new Dictionary<string, SyntaxTree?>(StringComparer.Ordinal);

        var plans = new List<MethodPlan>();
        foreach (TypeDefinition type in module.GetTypes())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsRuntime(type))
            {
                continue;
            }

            foreach (MethodDefinition method in type.Methods)
            {
                if (!method.HasBody || !method.DebugInformation.HasSequencePoints)
                {
                    continue;
                }

                SequencePoint? first = method.DebugInformation.SequencePoints.FirstOrDefault(p => !p.IsHidden);
                if (first is null || Tree(first.Document.Url) is not { } tree)
                {
                    continue;
                }

                bool generated = request.IsGenerated(tree);
                string reportPath = request.ReportPath(tree);
                if ((request.Mode == IlMutationMode.Generated && !generated) || !request.IsIncluded(tree, reportPath))
                {
                    continue;
                }

                if (Plan(method, request, tree, reportPath, generated, Tree) is { } plan)
                {
                    plans.Add(plan);
                }
            }
        }

        // Ids in file, then source order, like source mutants (metadata order puts closures and state machines last).
        int nextId = request.FirstId;
        foreach (MethodPlan plan in plans
            .OrderBy(p => p.ReportPath, StringComparer.Ordinal)
            .ThenBy(p => p.Points[p.Sites[0].Instructions[0]].StartLine)
            .ThenBy(p => p.Points[p.Sites[0].Instructions[0]].StartColumn))
        {
            nextId = Place(plan, isActive, nextId, mutants);
            if (plan.Generated && !sources.ContainsKey(plan.ReportPath))
            {
                sources[plan.ReportPath] = plan.Tree.GetText(cancellationToken).ToString();
            }
        }

        // MutantControl sizes its hit counters by MutantCount: count the IL mutants too.
        SetMutantCount(countGetter, nextId - 1);

        if (module.Assembly.Name.HasPublicKey && mutants.Count > 0)
        {
            warnings.Add($"{module.Assembly.Name.Name} is strong-named: the IL-mutated assembly keeps its public key but is not re-signed. .NET (Core) and full-trust .NET Framework do not check the signature.");
        }

        using var peOut = new MemoryStream();
        using var pdbOut = new MemoryStream();
        module.Write(peOut, new WriterParameters
        {
            WriteSymbols = true,
            SymbolWriterProvider = new PortablePdbWriterProvider(),
            SymbolStream = pdbOut,
            DeterministicMvid = true,
        });

        return new IlRewriteResult
        {
            Assembly = peOut.ToArray(),
            Pdb = pdbOut.ToArray(),
            Mutants = mutants,
            SourceTexts = sources,
            Warnings = warnings,
        };

        SyntaxTree? Tree(string url)
        {
            if (!documents.TryGetValue(url, out SyntaxTree? tree))
            {
                // The PDB holds the tree's path, unless a path map rewrote it: then match the longest path suffix.
                if (!request.Trees.TryGetValue(url, out tree))
                {
                    string normalized = url.Replace('\\', '/');
                    tree = request.Trees
                        .Where(t => normalized.EndsWith(t.Key.Replace('\\', '/').TrimStart('/'), StringComparison.Ordinal)
                            || t.Key.Replace('\\', '/').EndsWith(normalized.TrimStart('/'), StringComparison.Ordinal))
                        .OrderByDescending(t => t.Key.Length)
                        .Select(t => t.Value)
                        .FirstOrDefault();
                }

                documents[url] = tree;
            }

            return tree;
        }
    }

    private static bool IsRuntime(TypeDefinition type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type.Namespace == "MutateNet.Runtime";
    }

    /// <summary>A method with sites to mutate, before ids are assigned.</summary>
    private sealed record MethodPlan(MethodDefinition Method, SyntaxTree Tree, string ReportPath, bool Generated, List<IlSite> Sites, Dictionary<Instruction, SequencePoint> Points);

    private static MethodPlan? Plan(MethodDefinition method, IlRewriteRequest request, SyntaxTree tree, string reportPath, bool generated, Func<string, SyntaxTree?> treeOf)
    {
        MethodBody body = method.Body;
        body.SimplifyMacros();

        // Each instruction belongs to the last sequence point at or before it; hidden ones mark compiler plumbing.
        IDictionary<Instruction, SequencePoint> mapping = method.DebugInformation.GetSequencePointMapping();
        var pointOf = new Dictionary<Instruction, SequencePoint>();
        SequencePoint? current = null;
        foreach (Instruction instruction in body.Instructions)
        {
            if (mapping.TryGetValue(instruction, out SequencePoint? point))
            {
                current = point;
            }

            if (current is { IsHidden: false } && treeOf(current.Document.Url) == tree)
            {
                pointOf[instruction] = current;
            }
            else if (instruction.OpCode.Code is Code.Brtrue or Code.Brfalse && instruction.Previous is { OpCode.Code: Code.Ldloc } load
                && load.Previous is { OpCode.Code: Code.Stloc } store && store.Operand == load.Operand && pointOf.TryGetValue(store, out SequencePoint? condition))
            {
                // A debug build stores an if's condition in a local, then branches on it under a hidden sequence
                // point: the branch belongs to the condition's statement.
                pointOf[instruction] = condition;
            }
        }

        List<IlSite> sites = IlMutators.FindSites(method, pointOf.ContainsKey, request.Enabled);
        if (sites.Count == 0)
        {
            body.OptimizeMacros();
            return null;
        }

        return new MethodPlan(method, tree, reportPath, generated, sites, pointOf);
    }

    private static int Place(MethodPlan plan, MethodDefinition isActive, int nextId, List<Mutant> mutants)
    {
        MethodDefinition method = plan.Method;
        MethodBody body = method.Body;
        string reportPath = plan.ReportPath;
        MutantKey bodyHash = BodyHash(body);
        SourceText text = plan.Tree.GetText();
        bool runsOnce = (method.IsConstructor && method.IsStatic)
            || method.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.ModuleInitializerAttribute");
        var placements = new List<(IlSite Site, int[] Ids)>();
        foreach (IlSite site in plan.Sites)
        {
            SequencePoint point = plan.Points[site.Instructions[0]];
            var ids = new int[site.Candidates.Count];
            for (int c = 0; c < site.Candidates.Count; c++)
            {
                IlCandidate candidate = site.Candidates[c];
                ids[c] = nextId++;
                mutants.Add(new Mutant
                {
                    Id = ids[c],
                    Key = MutantKeyBuilder.Create()
                        .Append(reportPath)
                        .Append(Stable(method.FullName))
                        .Append(bodyHash.ToString())
                        .Append(candidate.MutatorId)
                        .Append(site.Index)
                        .Append(site.Instructions.Length)
                        .Build(),
                    MutatorId = candidate.MutatorId,
                    Description = candidate.Description,
                    FilePath = reportPath,
                    Location = Location(text, point),
                    OriginalText = candidate.OriginalText,
                    ReplacementText = candidate.ReplacementText,
                    RunsOncePerProcess = runsOnce,
                    Origin = "il",
                });
            }

            placements.Add((site, ids));
        }

        foreach (var (site, ids) in placements)
        {
            Place(body, isActive, site, ids);
        }

        body.OptimizeMacros();
        return nextId;
    }

    /// <summary>
    /// Places one site's mutants. The site's first instruction object is reused as the start of the switch, so every
    /// branch, exception region and sequence point that referred to it now refers to the switch:
    /// <code>
    /// first:  ldc.i4 id1; call MutantControl.Is; brtrue M1
    ///         ldc.i4 id2; call MutantControl.Is; brtrue M2
    ///         (the original instructions); br join
    /// M1:     (mutant 1); br join
    /// M2:     (mutant 2)
    /// join:   (the instruction after the site; a site's other instructions stay there as nops)
    /// </code>
    /// The evaluation stack is the same on every path, and nothing leaves the site's exception region.
    /// </summary>
    private static void Place(MethodBody body, MethodDefinition isActive, IlSite site, int[] ids)
    {
        ILProcessor il = body.GetILProcessor();
        Instruction first = site.Instructions[0];
        Instruction[] original = [.. site.Instructions.Select(Clone)];
        Instruction join = site.Instructions.Length > 1 ? site.Instructions[1] : first.Next;
        for (int i = 1; i < site.Instructions.Length; i++)
        {
            site.Instructions[i].OpCode = OpCodes.Nop;
            site.Instructions[i].Operand = null;
        }

        Instruction[][] mutated = [.. site.Candidates.Select(c => c.Build())];
        var sequence = new List<Instruction>();
        for (int m = 0; m < ids.Length; m++)
        {
            if (m > 0)
            {
                sequence.Add(Instruction.Create(OpCodes.Ldc_I4, ids[m]));
            }

            sequence.Add(Instruction.Create(OpCodes.Call, isActive));
            sequence.Add(Instruction.Create(OpCodes.Brtrue, mutated[m][0]));
        }

        sequence.AddRange(original);
        sequence.Add(Instruction.Create(OpCodes.Br, join));
        for (int m = 0; m < mutated.Length; m++)
        {
            sequence.AddRange(mutated[m]);
            if (m < mutated.Length - 1)
            {
                sequence.Add(Instruction.Create(OpCodes.Br, join));
            }
        }

        first.OpCode = OpCodes.Ldc_I4;
        first.Operand = ids[0];
        Instruction after = first;
        foreach (Instruction instruction in sequence)
        {
            il.InsertAfter(after, instruction);
            after = instruction;
        }
    }

    private static Instruction Clone(Instruction instruction)
    {
        Instruction copy = Instruction.Create(OpCodes.Nop);
        copy.OpCode = instruction.OpCode;
        copy.Operand = instruction.Operand;
        return copy;
    }

    private static void SetMutantCount(MethodDefinition getter, int count)
    {
        getter.Body.SimplifyMacros();
        Instruction constant = getter.Body.Instructions.Single(i => i.OpCode.Code == Code.Ldc_I4);
        constant.Operand = count;
        getter.Body.OptimizeMacros();
    }

    private static SourceLocation Location(SourceText text, SequencePoint point)
    {
        int Position(int line, int column)
        {
            if (line < 1 || line > text.Lines.Count)
            {
                return 0;
            }

            TextLine textLine = text.Lines[line - 1];
            return Math.Min(textLine.Start + Math.Max(0, column - 1), textLine.End);
        }

        int start = Position(point.StartLine, point.StartColumn);
        int end = Math.Max(start, Position(point.EndLine, point.EndColumn));
        return new SourceLocation(point.StartLine, point.StartColumn, point.EndLine, point.EndColumn, start, end - start);
    }

    /// <summary>A hash of the method's instructions, so a mutant's key changes when its method does.</summary>
    private static MutantKey BodyHash(MethodBody body)
    {
        MutantKeyBuilder builder = MutantKeyBuilder.Create();
        foreach (Instruction instruction in body.Instructions)
        {
            builder.Append(instruction.OpCode.Name);
            builder.Append(instruction.Operand switch
            {
                null => "",
                Instruction target => target.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Instruction[] targets => string.Join(",", targets.Select(t => t.Offset)),
                IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => Stable(instruction.Operand.ToString() ?? ""),
            });
        }

        return builder.Build();
    }
}
