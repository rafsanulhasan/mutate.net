using System.Globalization;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using MutateNet.Core;

namespace MutateNet.Mtp;

/// <summary>
/// Writes a copy of a project's original assembly that records which of its code runs: a probe at each statement (a sequence
/// point of the .pdb), as Coverlet has, and one on each way a conditional jump can go. A probe adds to its own counter on the <see cref="ControlPage"/> of the test host, so nothing has to be written when the host ends, and several
/// assemblies can share a page.
/// </summary>
/// <remarks>
/// Works on the compiled code, so C#, F# and Razor files are all the same to it. Left out: what
/// <c>[ExcludeFromCodeCoverage]</c> marks, files that are not the project's own (the output of source generators and
/// other files under <c>obj</c>), and jumps the compiler added on its own (state machines, cached lambdas).
/// </remarks>
internal sealed partial class CoverageInstrumenter
{
    private const string ProbeNamespace = "MutateNet.Runtime";
    private const string ProbeType = "CodeCoverageProbes";
    private const string ExcludeAttribute = "System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute";

    private readonly List<Probe> _probes = [];

    private int _goals;

    /// <summary>What a probe stands for: a statement, or one way of a jump.</summary>
    private sealed record Probe(string Project, string File, int StartLine, int EndLine, string Method, bool Lambda, Way? Way);

    /// <summary>A way that a jump can go.</summary>
    /// <param name="Name">Tells it from the other ways in the file.</param>
    /// <param name="Jump">The jump, by its first probe.</param>
    /// <param name="Goal">The code it leads to; the same number for all ways there from the same statement.</param>
    private sealed record Way(string Name, int Jump, int Goal);

    /// <summary>The highest counter in use, for the size of the page.</summary>
    public int Count => _probes.Count;

    /// <summary>
    /// Writes the assembly with probes, and its .pdb, to <paramref name="outputDirectory"/>. Null when it worked, else why its coverage
    /// cannot be measured.
    /// </summary>
    /// <param name="assemblyPath">The original assembly, in the test output.</param>
    /// <param name="projectPath">The project it was built from.</param>
    /// <param name="outputDirectory">Where the copy goes, under the same name.</param>
    public string? Instrument(string assemblyPath, string projectPath, string outputDirectory)
    {
        string name = Path.GetFileName(assemblyPath);
        int before = _probes.Count;
        try
        {
            using var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(assemblyPath)!);
            using ModuleDefinition module = ModuleDefinition.ReadModule(assemblyPath, new ReaderParameters
            {
                SymbolReaderProvider = new DefaultSymbolReaderProvider(throwIfNoSymbol: false),
                AssemblyResolver = resolver,
            });
            if (!module.HasSymbols)
            {
                return $"{name} has no debug symbols (.pdb).";
            }

            if ((module.Attributes & ModuleAttributes.ILOnly) == 0)
            {
                return $"{name} is not a pure .NET assembly.";
            }

            var files = new ProjectFiles(projectPath, module);
            FieldReference page = AddProbeType(module, out Instruction size);
            bool any = false;
            if (!IsExcluded(module.Assembly))
            {
                foreach (TypeDefinition type in module.GetTypes().Where(t => t.Namespace != ProbeNamespace && !IsExcluded(t)).ToArray())
                {
                    // Constructors last: a line with both a property and its initial value belongs to the property.
                    foreach (MethodDefinition method in type.Methods.Where(m => m.HasBody && !IsExcluded(m)).OrderBy(m => m.IsConstructor))
                    {
                        any |= Instrument(method, page, projectPath, files);
                    }
                }
            }

            if (!any)
            {
                return $"{name} has no code of the project's own files.";
            }

            size.Operand = ControlPage.HeaderSize + ((_probes.Count + 1) * sizeof(int));
            // The strong name no longer matches the content. .NET does not check it, but the flag would be a lie.
            module.Attributes &= ~ModuleAttributes.StrongNameSigned;
            Directory.CreateDirectory(outputDirectory);
            module.Write(Path.Combine(outputDirectory, name), new WriterParameters { SymbolWriterProvider = new PortablePdbWriterProvider() });
            return null;
        }
        catch (Exception ex) when (ex is BadImageFormatException or AssemblyResolutionException or SymbolsNotFoundException or SymbolsNotMatchingException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            _probes.RemoveRange(before, _probes.Count - before);
            return $"{name} could not be prepared: {ex.Message}";
        }
    }

    /// <summary>What ran, by the project it belongs to, from the page's counters (<see cref="ControlPage.ReadHitCounts"/>).</summary>
    public IReadOnlyDictionary<string, CodeCoverage> Read(int[] counts)
    {
        var projects = new Dictionary<string, CodeCoverage>(StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<(string Project, string File), (Probe Probe, bool Covered)> file in _probes.Select((probe, i) => (Probe: probe, Covered: counts[i + 1] != 0)).GroupBy(p => (p.Probe.Project, p.Probe.File)))
        {
            if (!projects.TryGetValue(file.Key.Project, out CodeCoverage? coverage))
            {
                projects[file.Key.Project] = coverage = new CodeCoverage();
            }

            Read(file.Key.File, [.. file], coverage);
        }

        return projects;
    }

    // Lines are counted as Coverlet does, so that the figures agree with it.
    private static void Read(string file, (Probe Probe, bool Covered)[] probes, CodeCoverage coverage)
    {
        // A compiler asks several times for one decision: "a || b" and the cases of a switch have several jumps to the same code. So a
        // way was taken when its jump ran and one of the jumps of the statement went there. Code that ran because the code before it
        // ended says nothing: after an if without else, that happens when the condition was true.
        Way[] taken = [.. probes.Where(p => p.Covered).Select(p => p.Probe.Way).OfType<Way>()];
        HashSet<int> jumps = [.. taken.Select(w => w.Jump)];
        HashSet<int> goals = [.. taken.Select(w => w.Goal)];

        // How long the shortest statement on each line is.
        var shortest = new Dictionary<int, int>();
        foreach ((Probe probe, _) in probes.Where(p => p.Probe.Way is null))
        {
            for (int line = probe.StartLine; line <= probe.EndLine; line++)
            {
                shortest[line] = Math.Min(shortest.GetValueOrDefault(line, int.MaxValue), probe.EndLine - probe.StartLine);
            }
        }

        var ran = new HashSet<int>();
        var owners = new Dictionary<int, string>();
        foreach ((Probe probe, bool covered) in probes)
        {
            if (probe.Way is { } way)
            {
                coverage.AddBranch(file, way.Name, probe.StartLine, jumps.Contains(way.Jump) && goals.Contains(way.Goal));
                continue;
            }

            if (probe.Lambda)
            {
                coverage.AddMethod(file, probe.Method, covered);
            }

            for (int line = probe.StartLine; line <= probe.EndLine; line++)
            {
                // A line belongs to the first method on it, and a method without a line of its own (the properties of a one-line
                // record) does not count as one. A lambda always does: the statement around it runs without it.
                owners.TryAdd(line, probe.Method);
                if (probe.Lambda)
                {
                    coverage.AddPart(file, probe.Method, line, covered);
                }

                // A statement over several lines says nothing about the lines of a lambda in it: that has statements of its own.
                if (covered && shortest[line] == probe.EndLine - probe.StartLine)
                {
                    ran.Add(line);
                }
            }
        }

        HashSet<string> lambdas = [.. probes.Where(p => p.Probe.Lambda).Select(p => p.Probe.Method)];
        foreach ((int line, string method) in owners)
        {
            coverage.AddLine(file, line, ran.Contains(line));
            if (!lambdas.Contains(method))
            {
                coverage.AddMethod(file, method, ran.Contains(line));
            }
        }
    }

    private bool Instrument(MethodDefinition method, FieldReference page, string project, ProjectFiles files)
    {
        MethodBody body = method.Body;
        IDictionary<Instruction, SequencePoint> points = method.DebugInformation.GetSequencePointMapping();
        if (!points.Values.Any(p => !p.IsHidden && files.Find(p.Document.Url) is not null))
        {
            return false;
        }

        string name = method.FullName;
        bool lambda = IsLambda(method);
        // The branches first: which ones count is decided on the code as it was compiled.
        var branches = new List<(Instruction Jump, SequencePoint Point)>();
        SequencePoint? current = null;
        CompilerJumps compilerJumps = new(method, points);
        foreach (Instruction instruction in body.Instructions)
        {
            // A debug build evaluates the condition of an if first and jumps under a hidden point, so those do not say whose jump it is.
            if (points.TryGetValue(instruction, out SequencePoint? point) && !point.IsHidden)
            {
                current = point;
            }

            if (instruction.OpCode.FlowControl == FlowControl.Cond_Branch
                && current is not null
                && files.Find(current.Document.Url) is not null
                && !compilerJumps.Contains(instruction))
            {
                branches.Add((instruction, current));
            }
        }

        var statements = new List<(Instruction Start, int Id)>();
        foreach ((Instruction start, SequencePoint point) in points.Where(p => !p.Value.IsHidden))
        {
            if (files.Find(point.Document.Url) is { } file)
            {
                _probes.Add(new Probe(project, file, point.StartLine, Math.Max(point.StartLine, point.EndLine), name, lambda, null));
                statements.Add((start, _probes.Count));
            }
        }

        // Numbered within the method and line, so that builds for other frameworks give the same names.
        var ways = new List<(Instruction Jump, int First)>();
        // F# asks before "for i in 1..n" whether there is a turn at all, and after each whether it was the last: two statements of one line.
        bool byLine = method.Module.AssemblyReferences.Any(a => a.Name == "FSharp.Core");
        var goals = new Dictionary<(object, Instruction), int>();
        foreach ((int ordinal, (Instruction jump, SequencePoint point)) in branches.GroupBy(b => (b.Point.Document.Url, b.Point.StartLine)).SelectMany(line => line.Index()))
        {
            string file = files.Find(point.Document.Url)!;
            int first = _probes.Count + 1;
            object statement = byLine ? point.StartLine : point;
            ways.Add((jump, first));
            foreach ((int way, Instruction to) in WaysOf(jump).Index())
            {
                Instruction destination = Destination(to, points);
                if (!goals.TryGetValue((statement, destination), out int goal))
                {
                    goals[(statement, destination)] = goal = ++_goals;
                }

                _probes.Add(new Probe(project, file, point.StartLine, point.StartLine, name, lambda, new Way(string.Create(CultureInfo.InvariantCulture, $"{name}#{ordinal}.{way}"), first, goal)));
            }
        }

        body.SimplifyMacros();
        ILProcessor il = body.GetILProcessor();
        foreach ((Instruction jump, int first) in ways)
        {
            PlaceWays(il, page, jump, first);
        }

        foreach ((Instruction start, int id) in statements)
        {
            // The probe takes the place of the instruction, which moves behind it: jumps, exception handlers and the
            // sequence point all refer to the instruction object, and so arrive at the probe.
            Instruction original = il.Create(OpCodes.Nop);
            (original.OpCode, original.Operand) = (start.OpCode, start.Operand);
            Instruction[] code = ProbeCode(il, page, id);
            (start.OpCode, start.Operand) = (code[0].OpCode, code[0].Operand);
            InsertAfter(il, start, code.Skip(1).Append(original));
        }

        return true;
    }

    /// <summary>The ways a jump can go: on, and to each of its targets.</summary>
    private static Instruction[] WaysOf(Instruction jump) => [jump.Next, .. jump.Operand as Instruction[] ?? [(Instruction)jump.Operand]];

    /// <summary>
    /// Puts a probe on each way of a jump itself, not at the code it leads to, which other code can reach too:
    /// <c>jump W; probe; br next; W: probe; br target; next:</c>. All of it is next to the jump, since a jump can't leave a try block.
    /// </summary>
    private static void PlaceWays(ILProcessor il, FieldReference page, Instruction jump, int first)
    {
        Instruction[] targets = WaysOf(jump);
        Instruction[][] code = [.. targets.Select((to, way) => (Instruction[])[.. ProbeCode(il, page, first + way), il.Create(OpCodes.Br, to)])];
        jump.Operand = jump.Operand is Instruction[] ? code.Skip(1).Select(c => c[0]).ToArray() : code[1][0];
        InsertAfter(il, jump, code.SelectMany(c => c));
    }

    private static void InsertAfter(ILProcessor il, Instruction last, IEnumerable<Instruction> code)
    {
        foreach (Instruction next in code)
        {
            il.InsertAfter(last, next);
            last = next;
        }
    }

    /// <summary>Whether a method is a lambda or a local function; the code of an async one is in a class with its name.</summary>
    private static bool IsLambda(MethodDefinition method) =>
        LambdaName().IsMatch(method.Name) || LambdaName().IsMatch(method.DeclaringType.Name)
        // F# makes a class of each, with a name such as total@12.
        || (method.Name is "Invoke" && method.DeclaringType is { BaseType: { } function } type && type.Name.Contains('@', StringComparison.Ordinal)
            && function.FullName.Contains("Microsoft.FSharp.Core.", StringComparison.Ordinal));

    [GeneratedRegex(">[bg]__")]
    private static partial Regex LambdaName();

    /// <summary>Where a jump ends up when it only leads to other jumps, unless they are statements (<c>continue</c>).</summary>
    private static Instruction Destination(Instruction instruction, IDictionary<Instruction, SequencePoint> points)
    {
        // An endless loop without a statement in it leads to itself.
        var seen = new HashSet<Instruction>();
        while (instruction.OpCode.Code is Code.Br or Code.Br_S && !(points.TryGetValue(instruction, out SequencePoint? point) && !point.IsHidden) && seen.Add(instruction))
        {
            instruction = (Instruction)instruction.Operand;
        }

        return instruction;
    }

    // page[header + id] = 1. Threads may write at once: they all write the same.
    private static Instruction[] ProbeCode(ILProcessor il, FieldReference page, int id) =>
    [
        il.Create(OpCodes.Ldsfld, page),
        il.Create(OpCodes.Ldc_I4, ControlPage.HeaderSize + (id * sizeof(int))),
        il.Create(OpCodes.Add),
        il.Create(OpCodes.Ldc_I4_1),
        il.Create(OpCodes.Stind_I4),
    ];

    private static bool HasExclude(ICustomAttributeProvider member) =>
        member.HasCustomAttributes && member.CustomAttributes.Any(a => a.AttributeType.FullName == ExcludeAttribute);

    private static bool IsExcluded(AssemblyDefinition assembly) => HasExclude(assembly);

    private static bool IsExcluded(TypeDefinition type) =>
        HasExclude(type) || (type.DeclaringType is { } outer && (IsExcluded(outer) || IsPartOfExcluded(outer, type.Name)));

    private static bool IsExcluded(MethodDefinition method)
    {
        if (HasExclude(method) || HasExcludedOwner(method))
        {
            return true;
        }

        // Lambdas are in the class or in a compiler-made class next to its methods; local functions are in the class.
        TypeDefinition owner = method.DeclaringType;
        while (owner.Name.StartsWith("<>", StringComparison.Ordinal) && owner.DeclaringType is { } outer)
        {
            owner = outer;
        }

        return IsPartOfExcluded(owner, method.Name);
    }

    // The attribute of a property or event counts for its accessors.
    private static bool HasExcludedOwner(MethodDefinition method) =>
        (method.IsGetter || method.IsSetter) ? method.DeclaringType.Properties.Any(p => (p.GetMethod == method || p.SetMethod == method) && HasExclude(p))
        : (method.IsAddOn || method.IsRemoveOn) && method.DeclaringType.Events.Any(e => (e.AddMethod == method || e.RemoveMethod == method) && HasExclude(e));

    /// <summary>Whether a compiler-made name such as <c>&lt;Load&gt;b__0</c> stands for a part of a method that is left out.</summary>
    private static bool IsPartOfExcluded(TypeDefinition owner, string name)
    {
        if (MadeFrom().Match(name) is not { Success: true } match)
        {
            return false;
        }

        MethodDefinition[] methods = [.. owner.Methods.Where(m => m.Name == match.Groups[1].Value)];
        return methods.Length > 0 && methods.All(m => HasExclude(m) || HasExcludedOwner(m));
    }

    [GeneratedRegex("^<([^<>]+)>")]
    private static partial Regex MadeFrom();

    /// <summary>
    /// Adds the class that finds the page: <c>static readonly int* Page = Attach()</c>. The types it uses are looked up in netstandard, which
    /// every .NET has and forwards to where they really are, so the project's own references do not matter.
    /// </summary>
    private static FieldDefinition AddProbeType(ModuleDefinition module, out Instruction size)
    {
        AssemblyNameReference netstandard = module.AssemblyReferences.FirstOrDefault(r => r.Name == "netstandard")
            ?? new AssemblyNameReference("netstandard", new Version(2, 0, 0, 0)) { PublicKeyToken = [0xcc, 0x7b, 0x13, 0xff, 0xcd, 0x2d, 0xdd, 0x51] };
        if (!module.AssemblyReferences.Contains(netstandard))
        {
            module.AssemblyReferences.Add(netstandard);
        }

        TypeReference Type(string space, string name, bool value = false) => new(space, name, module, netstandard, value);
        MethodReference Method(TypeReference owner, string name, TypeReference returns, bool instance, params TypeReference[] parameters)
        {
            var method = new MethodReference(name, returns, owner) { HasThis = instance };
            foreach (TypeReference parameter in parameters)
            {
                method.Parameters.Add(new ParameterDefinition(parameter));
            }

            return method;
        }

        TypeSystem system = module.TypeSystem;
        TypeReference stream = Type("System.IO", "FileStream");
        TypeReference mapped = Type("System.IO.MemoryMappedFiles", "MemoryMappedFile");
        TypeReference access = Type("System.IO.MemoryMappedFiles", "MemoryMappedFileAccess", value: true);
        TypeReference view = Type("System.IO.MemoryMappedFiles", "MemoryMappedViewAccessor");
        TypeReference handle = Type("Microsoft.Win32.SafeHandles", "SafeMemoryMappedViewHandle");
        var bytes = new PointerType(system.Byte);

        var probes = new TypeDefinition(ProbeNamespace, ProbeType, TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit | TypeAttributes.NotPublic, system.Object);
        module.Types.Add(probes);
        var page = new FieldDefinition("Page", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly, bytes);
        probes.Fields.Add(page);

        var attach = new MethodDefinition("Attach", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, bytes);
        attach.Body.InitLocals = true;
        var pointer = new VariableDefinition(bytes);
        attach.Body.Variables.Add(pointer);
        ILProcessor il = attach.Body.GetILProcessor();
        const int ReadWrite = 3, Open = 3, ShareAll = 7;
        Instruction found = il.Create(OpCodes.Ldc_I4, Open);
        il.Emit(OpCodes.Ldstr, ControlPage.EnvironmentVariable);
        il.Emit(OpCodes.Call, Method(Type("System", "Environment"), "GetEnvironmentVariable", system.String, instance: false, system.String));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Brtrue, found);
        // A process that a test started without the variable: it counts into memory of its own.
        il.Emit(OpCodes.Pop);
        size = il.Create(OpCodes.Ldc_I4, 0);
        il.Append(size);
        il.Emit(OpCodes.Call, Method(Type("System.Runtime.InteropServices", "Marshal"), "AllocHGlobal", system.IntPtr, instance: false, system.Int32));
        il.Emit(OpCodes.Ret);
        il.Append(found);
        il.Emit(OpCodes.Ldc_I4, ReadWrite);
        il.Emit(OpCodes.Ldc_I4, ShareAll);
        il.Emit(OpCodes.Newobj, Method(stream, ".ctor", system.Void, instance: true, system.String,
            Type("System.IO", "FileMode", value: true), Type("System.IO", "FileAccess", value: true), Type("System.IO", "FileShare", value: true)));
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Ldc_I4_0); // MemoryMappedFileAccess.ReadWrite
        il.Emit(OpCodes.Ldc_I4_0); // HandleInheritability.None
        il.Emit(OpCodes.Ldc_I4_0); // leaveOpen
        il.Emit(OpCodes.Call, Method(mapped, "CreateFromFile", mapped, instance: false, stream, system.String, system.Int64, access,
            Type("System.IO", "HandleInheritability", value: true), system.Boolean));
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Conv_I8);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Callvirt, Method(mapped, "CreateViewAccessor", view, instance: true, system.Int64, system.Int64, access));
        il.Emit(OpCodes.Callvirt, Method(view, "get_SafeMemoryMappedViewHandle", handle, instance: true));
        // The pointer is never given back, so the view stays for the life of the process.
        il.Emit(OpCodes.Ldloca, pointer);
        il.Emit(OpCodes.Callvirt, Method(Type("System.Runtime.InteropServices", "SafeBuffer"), "AcquirePointer", system.Void, instance: true, new ByReferenceType(bytes)));
        il.Emit(OpCodes.Ldloc, pointer);
        il.Emit(OpCodes.Ret);
        probes.Methods.Add(attach);

        var initialize = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, system.Void);
        il = initialize.Body.GetILProcessor();
        il.Emit(OpCodes.Call, attach);
        il.Emit(OpCodes.Stsfld, page);
        il.Emit(OpCodes.Ret);
        probes.Methods.Add(initialize);
        return page;
    }

    /// <summary>Which source files count, and their paths in the report.</summary>
    private sealed class ProjectFiles
    {
        private readonly string _directory;
        private readonly Dictionary<string, string?> _paths;

        public ProjectFiles(string projectPath, ModuleDefinition module)
        {
            _directory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
            _paths = module.GetTypes().SelectMany(t => t.Methods).SelectMany(m => m.DebugInformation.SequencePoints).Select(p => p.Document.Url)
                .Distinct(StringComparer.Ordinal).ToDictionary(d => d, PathOf, StringComparer.Ordinal);
        }

        /// <summary>The path relative to the project, with forward slashes, or null for a file that is left out.</summary>
        public string? Find(string document) => _paths[document];

        private string? PathOf(string document)
        {
            if (Locate(document) is not { } file)
            {
                return null;
            }

            // Generated files, and sources that a NuGet package brought along.
            string path = Path.GetRelativePath(_directory, file).Replace('\\', '/');
            return path.StartsWith("obj/", StringComparison.OrdinalIgnoreCase)
                || (path.StartsWith("..", StringComparison.Ordinal) && path.Contains("/contentFiles/", StringComparison.OrdinalIgnoreCase))
                ? null
                : path;
        }

        private string? Locate(string document)
        {
            if (Path.IsPathFullyQualified(document) && File.Exists(document))
            {
                return Path.GetFullPath(document);
            }

            // Builds with mapped paths (ContinuousIntegrationBuild) write /_/src/File.cs for a file of the repository.
            if (!document.StartsWith("/_", StringComparison.Ordinal) || document.IndexOf('/', 1) is not (> 0 and int slash))
            {
                return null;
            }

            string relative = document[(slash + 1)..];
            for (string? directory = _directory; directory is not null; directory = Path.GetDirectoryName(directory))
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }

            return null;
        }
    }
}
