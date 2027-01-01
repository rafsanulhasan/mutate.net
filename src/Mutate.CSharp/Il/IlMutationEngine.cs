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

    private static string Stable(string name) => FileLocalChecksum().Replace(name, "F__");

    public static IlRewriteResult Rewrite(byte[] assembly, byte[] pdb, IlRewriteRequest request, CancellationToken cancellationToken)
    {
        using var peIn = new MemoryStream(assembly);
        using var pdbIn = new MemoryStream(pdb);
        // The references the project compiled against: the tool's own framework is not on disk in a single-file app.
        using var resolver = new DefaultAssemblyResolver();
        foreach (string directory in request.ReferenceDirectories)
        {
            resolver.AddSearchDirectory(directory);
        }
        using ModuleDefinition module = ModuleDefinition.ReadModule(peIn, new ReaderParameters
        {
            ReadingMode = ReadingMode.Immediate,
            ReadSymbols = true,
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
        Dictionary<string, SyntaxTree?> documents = module.GetTypes().SelectMany(t => t.Methods).SelectMany(m => m.DebugInformation.SequencePoints)
            .Select(p => p.Document.Url).Distinct().ToDictionary(url => url, Tree);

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
                plans.AddRange(Plans(method, request, documents));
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
            // The PDB holds the tree's path, unless a path map rewrote it: then match the longest path suffix.
            string normalized = url.Replace('\\', '/');
            return request.Trees.GetValueOrDefault(url) ?? request.Trees
                .Where(t => EndsWith(normalized, t.Key.Replace('\\', '/')) || EndsWith(t.Key.Replace('\\', '/'), normalized))
                .OrderByDescending(t => t.Key.Length)
                .Select(t => t.Value)
                .FirstOrDefault();
        }
    }

    /// <summary>Whether <paramref name="end"/> is the last folders and the file name of <paramref name="path"/>.</summary>
    private static bool EndsWith(string path, string end) => ("/" + path).EndsWith("/" + end.TrimStart('/'), StringComparison.Ordinal);

    private static bool IsRuntime(TypeDefinition type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type.Namespace == "MutateNet.Runtime";
    }

    /// <summary>A method's sites to mutate in one file, before ids are assigned.</summary>
    private sealed record MethodPlan(MethodDefinition Method, MutantKey BodyHash, SyntaxTree Tree, string ReportPath, bool Generated, List<IlSite> Sites, Dictionary<Instruction, SequencePoint> Points);

    /// <summary>
    /// The sites of a method, for each file it is from. Most methods are from one. The static constructor of a partial class holds the initializers of
    /// every file of the class.
    /// </summary>
    private static List<MethodPlan> Plans(MethodDefinition method, IlRewriteRequest request, Dictionary<string, SyntaxTree?> documents)
    {
        var plans = new List<MethodPlan>();
        SyntaxTree[] trees = [.. method.DebugInformation.SequencePoints.Where(p => !p.IsHidden).Select(p => documents[p.Document.Url]).OfType<SyntaxTree>().Distinct()
            .Where(t => (request.Mode != IlMutationMode.Generated || request.IsGenerated(t)) && request.IsIncluded(t, request.ReportPath(t)))];
        if (trees.Length == 0)
        {
            return plans;
        }

        MethodBody body = method.Body;
        body.SimplifyMacros();

        // Each instruction belongs to the last sequence point at or before it; hidden ones mark compiler plumbing.
        IDictionary<Instruction, SequencePoint> mapping = method.DebugInformation.GetSequencePointMapping();
        MutantKey bodyHash = BodyHash(body);
        foreach (SyntaxTree tree in trees)
        {
            var pointOf = new Dictionary<Instruction, SequencePoint>();
            SequencePoint? current = null;
            foreach (Instruction instruction in body.Instructions)
            {
                if (mapping.TryGetValue(instruction, out SequencePoint? point))
                {
                    current = point;
                }

                if (current is { IsHidden: false } && documents[current.Document.Url] == tree)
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
            if (sites.Count > 0)
            {
                plans.Add(new MethodPlan(method, bodyHash, tree, request.ReportPath(tree), request.IsGenerated(tree), sites, pointOf));
            }
        }

        body.OptimizeMacros();
        return plans;
    }

    /// <summary>
    /// Whether the site asks if a field was filled already (<c>_table ??= Load()</c>, <c>if (!s_ready) { s_ready = true; ... }</c>): its mutants only show in a
    /// process that has not filled it. Here that counts for instance fields too, since generated code keeps them in objects that the whole process shares.
    /// </summary>
    private static bool AsksWhetherFilled(MethodDefinition method, IlSite site)
    {
        if (site.Instructions[0].OpCode.Code is not (Code.Brtrue or Code.Brfalse or Code.Ceq or Code.Cgt_Un))
        {
            return false;
        }

        // Back over the comparison with null, zero or false, and over the local where a debug build keeps it.
        Instruction? before = site.Instructions[0].Previous;
        while (before is not null && (before.OpCode.Code is Code.Dup or Code.Ldnull or Code.Ceq or Code.Cgt_Un or Code.Stloc or Code.Nop
            || before is { OpCode.Code: Code.Ldc_I4, Operand: 0 } or { Operand: MethodReference { Name: "get_HasValue" } }
            || (before.OpCode.Code == Code.Ldloc && before.Previous is { OpCode.Code: Code.Stloc } store && store.Operand == before.Operand)))
        {
            before = before.Previous;
        }

        // The locals of an async method or an iterator are fields too, of an object that one call has for itself.
        return before is { OpCode.Code: Code.Ldfld or Code.Ldsfld or Code.Ldflda or Code.Ldsflda, Operand: FieldReference field }
            && !field.DeclaringType.Name.Contains(">d__", StringComparison.Ordinal)
            && method.Body.Instructions.Any(i => i.OpCode.Code is Code.Stfld or Code.Stsfld && i.Operand is FieldReference stored && stored.FullName == field.FullName);
    }

    private static int Place(MethodPlan plan, MethodDefinition isActive, int nextId, List<Mutant> mutants)
    {
        MethodDefinition method = plan.Method;
        MethodBody body = method.Body;
        string reportPath = plan.ReportPath;
        body.SimplifyMacros();
        SourceText text = plan.Tree.GetText();
        bool runsOnce = (method.IsConstructor && method.IsStatic)
            || method.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.ModuleInitializerAttribute");
        var placements = new List<(IlSite Site, int[] Ids)>();
        foreach (IlSite site in plan.Sites)
        {
            SequencePoint point = plan.Points[site.Instructions[0]];
            bool needsFreshHost = AsksWhetherFilled(method, site);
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
                        .Append(plan.BodyHash.ToString())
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
                    NeedsFreshHost = needsFreshHost,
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
        Instruction join = first.Next;
        for (int i = 1; i < site.Instructions.Length; i++)
        {
            site.Instructions[i].OpCode = OpCodes.Nop;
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
        (copy.OpCode, copy.Operand) = (instruction.OpCode, instruction.Operand);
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
            if (line > text.Lines.Count)
            {
                return 0; // a #line directive counts from another number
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
                _ => Stable($"{instruction.Operand}"),
            });
        }

        return builder.Build();
    }
}
