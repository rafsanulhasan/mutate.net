using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp;

/// <summary>
/// Makes FsCheck and CsCheck generate the same inputs every time a test runs, by rewriting the copy of their
/// assembly in the sandbox (never the original).
/// </summary>
/// <remarks>
/// <para>
/// Both libraries seed themselves from the clock, so a mutant that only some inputs reveal would be killed in one run
/// and survive the next, and the code a test covers would change too. Neither has a setting that fixes this from
/// outside: FsCheck has none at all, and CsCheck's <c>CsCheck_Seed</c> fixes only the first of its iterations.
/// </para>
/// <para>
/// After the rewrite, each test starts from the seed, whatever ran before it in the same process: the position in the
/// sequence is kept in an <see cref="AsyncLocal{T}"/>, which test frameworks reset for every test. Several checks in
/// one test go on from each other, so they do not all see the same inputs. CsCheck's samplers also run on one thread,
/// since which thread takes an iteration decides its input, and so does <c>Faster</c>, whose measurements would
/// compete with each other and with the other test hosts; the threads <c>SampleParallel</c> runs operations on stay.
/// How many inputs <c>Faster</c> tries still depends on the time they take.
/// A seed that a test sets itself (<c>Replay</c>, <c>seed:</c>) still applies.
/// </para>
/// </remarks>
public static class PropertyTestInputs
{
    /// <summary>The seed used unless the user picks one.</summary>
    public const long DefaultSeed = 0;

    private const string HelperNamespace = "MutateNet.Runtime";
    private const string HelperName = "FixedInputs";

    /// <summary>
    /// Rewrites the libraries found in <paramref name="directory"/>. A version whose code is not as expected is left as
    /// it is and named in <see cref="PropertyTestInputsResult.Unsupported"/>.
    /// </summary>
    public static PropertyTestInputsResult Fix(string directory, long seed)
    {
        var fixedLibraries = new List<string>();
        var unsupported = new List<string>();
        foreach ((string library, Func<ModuleDefinition, long, bool> rewrite) in ((string, Func<ModuleDefinition, long, bool>)[])[("CsCheck", RewriteCsCheck), ("FsCheck", RewriteFsCheck)])
        {
            string path = Path.Combine(directory, library + ".dll");
            if (!File.Exists(path))
            {
                continue;
            }

            bool done;
            try
            {
                done = Rewrite(path, directory, module => rewrite(module, seed));
            }
            catch (Exception ex) when (ex is BadImageFormatException or AssemblyResolutionException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                done = false;
            }

            (done ? fixedLibraries : unsupported).Add(library);
        }

        return new(fixedLibraries, unsupported);
    }

    private static bool Rewrite(string path, string directory, Func<ModuleDefinition, bool> rewrite)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(directory);
        using var output = new MemoryStream();
        // From memory, so that the file can be replaced.
        using (var input = new MemoryStream(File.ReadAllBytes(path)))
        using (ModuleDefinition module = ModuleDefinition.ReadModule(input, new ReaderParameters { AssemblyResolver = resolver }))
        {
            if (!rewrite(module))
            {
                return false;
            }

            // The strong name no longer matches the content. .NET does not check it, but the flag would be a lie.
            module.Attributes &= ~ModuleAttributes.StrongNameSigned;
            module.Write(output);
        }

        // The file may be a hard link to the user's build output or NuGet cache: writing into it would change that too,
        // so the link goes and a new file takes its place.
        string replacement = path + ".mutate";
        File.WriteAllBytes(replacement, output.ToArray());
        File.Move(replacement, path, overwrite: true);
        return true;
    }

    /// <summary>
    /// CsCheck: the samplers take their generator from <c>FixedInputs.Current</c> instead of the clock-seeded
    /// <c>PCG.ThreadPCG</c>, and their <c>threads</c> argument becomes 1.
    /// </summary>
    private static bool RewriteCsCheck(ModuleDefinition module, long seed)
    {
        TypeDefinition? pcg = module.GetType("CsCheck.PCG");
        TypeDefinition? check = module.GetType("CsCheck.Check");
        MethodDefinition? create = pcg?.Methods.FirstOrDefault(m => m.IsConstructor && m.Parameters is [{ ParameterType.MetadataType: MetadataType.UInt32 }, { ParameterType.MetadataType: MetadataType.UInt64 }]);
        if (pcg is null || check is null || create is null)
        {
            return false;
        }

        // static PCG get_Current() { var p = s_state.Value; if (p == null) s_state.Value = p = new PCG(1, seed); return p; }
        (TypeDefinition helper, FieldDefinition state, GenericInstanceType stateType) = AddHelper(module, pcg);
        var current = new MethodDefinition("get_Current", MethodAttributes.Public | MethodAttributes.Static, pcg);
        current.Body.InitLocals = true;
        current.Body.Variables.Add(new VariableDefinition(pcg));
        ILProcessor il = current.Body.GetILProcessor();
        Instruction end = il.Create(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Callvirt, StateMethod(module, stateType, "get_Value"));
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Brtrue, end);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ldc_I8, Spread(seed));
        il.Emit(OpCodes.Newobj, create);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Callvirt, StateMethod(module, stateType, "set_Value"));
        il.Append(end);
        il.Emit(OpCodes.Ret);
        helper.Methods.Add(current);

        int calls = 0;
        foreach (MethodDefinition method in WithNested(check).SelectMany(t => t.Methods).Where(m => m.HasBody && IsSampler(m)))
        {
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (instruction.Operand is MethodReference { Name: "get_ThreadPCG", DeclaringType.FullName: "CsCheck.PCG" })
                {
                    instruction.Operand = current;
                    calls++;
                }
            }

            if (method.DeclaringType == check && method.Parameters.FirstOrDefault(p => p.Name == "threads" && p.ParameterType.MetadataType == MetadataType.Int32) is { } threads)
            {
                ILProcessor body = method.Body.GetILProcessor();
                Instruction first = method.Body.Instructions[0];
                body.InsertBefore(first, body.Create(OpCodes.Ldc_I4_1));
                body.InsertBefore(first, body.Create(OpCodes.Starg, threads));
            }
        }

        return calls > 0;
    }

    /// <summary>
    /// The sampling methods, their workers and their closures, by name. SampleParallel is not one: it samples on one
    /// thread itself, and its <c>threads</c> argument says how many threads run the operations.
    /// </summary>
    private static bool IsSampler(MethodDefinition method)
    {
        string name = method.Name;
        for (TypeDefinition? type = method.DeclaringType; type?.DeclaringType is not null; type = type.DeclaringType)
        {
            name = $"{type.Name}/{name}";
        }

        return (name.Contains("Sample", StringComparison.Ordinal) || name.Contains("Single", StringComparison.Ordinal) || name.Contains("Faster", StringComparison.Ordinal))
            && !name.Contains("SampleParallel", StringComparison.Ordinal)
            && !name.Contains("SampleConcurrent", StringComparison.Ordinal);
    }

    /// <summary>
    /// FsCheck: a seed made from the clock becomes the next number of a fixed sequence. 3.x has one place for it. In
    /// 2.x the F# compiler copied <c>newSeed</c>'s <c>mkStdGen DateTime.Now.Ticks</c> into its callers.
    /// </summary>
    private static bool RewriteFsCheck(ModuleDefinition module, long seed)
    {
        TypeDefinition? random = module.GetType("FsCheck.Random");
        TypeDefinition? rnd = module.GetType("FsCheck.Rnd");
        MethodDefinition? create3 = random?.Methods.FirstOrDefault(m => m is { Name: "Create", HasParameters: false });
        MethodDefinition? fromSeed = rnd?.Methods.FirstOrDefault(m => m.IsConstructor && m.Parameters is [{ ParameterType.MetadataType: MetadataType.UInt64 }]);
        if (create3 is not null && fromSeed is not null)
        {
            MethodDefinition number = AddSequence(module, seed);
            create3.Body = new MethodBody(create3);
            ILProcessor body = create3.Body.GetILProcessor();
            body.Emit(OpCodes.Call, number);
            body.Emit(OpCodes.Newobj, fromSeed);
            body.Emit(OpCodes.Ret);
            return true;
        }

        (MethodDefinition Method, Instruction Ticks)[] clocks =
            [.. module.Types.SelectMany(WithNested).SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions
                .Where(i => i.Operand is MethodReference { Name: "mkStdGen" } && i.Previous?.Operand is MethodReference { Name: "get_Ticks" })
                .Select(i => (m, i.Previous)))];
        if (clocks.Length == 0)
        {
            return false;
        }

        MethodDefinition next = AddSequence(module, seed);
        foreach ((MethodDefinition method, Instruction ticks) in clocks)
        {
            ILProcessor body = method.Body.GetILProcessor();
            Instruction pop = body.Create(OpCodes.Pop);
            body.InsertAfter(ticks, pop);
            body.InsertAfter(pop, body.Create(OpCodes.Call, next));
        }

        return true;
    }

    /// <summary>Adds the method that returns the next seed of the sequence that starts at <paramref name="seed"/>.</summary>
    private static MethodDefinition AddSequence(ModuleDefinition module, long seed)
    {
        // static long Next() { long n = s_state.Value; s_state.Value = n + 1; return ((n * step) + seed) & long.MaxValue; }
        TypeReference int64 = module.TypeSystem.Int64;
        (TypeDefinition helper, FieldDefinition state, GenericInstanceType stateType) = AddHelper(module, int64);
        var next = new MethodDefinition("Next", MethodAttributes.Public | MethodAttributes.Static, int64);
        next.Body.InitLocals = true;
        next.Body.Variables.Add(new VariableDefinition(int64));
        ILProcessor il = next.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Callvirt, StateMethod(module, stateType, "get_Value"));
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldsfld, state);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Ldc_I8, 1L);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Callvirt, StateMethod(module, stateType, "set_Value"));
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Ldc_I8, Step);
        il.Emit(OpCodes.Mul);
        il.Emit(OpCodes.Ldc_I8, Spread(seed));
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I8, long.MaxValue);
        il.Emit(OpCodes.And);
        il.Emit(OpCodes.Ret);
        helper.Methods.Add(next);
        return next;
    }

    private const long Step = 0x1FB21C651E98DF25;

    /// <summary>Small seeds (0, 1, 2) turned into numbers far apart, so that their sequences have nothing in common.</summary>
    private static long Spread(long seed)
    {
        ulong z = unchecked((ulong)seed + 0x9E3779B97F4A7C15UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return (long)((z ^ (z >> 31)) & long.MaxValue);
    }

    /// <summary>Adds <c>static class FixedInputs { static readonly AsyncLocal&lt;T&gt; s_state = new(); }</c>.</summary>
    private static (TypeDefinition Helper, FieldDefinition State, GenericInstanceType StateType) AddHelper(ModuleDefinition module, TypeReference value)
    {
        // Named through the runtime's own core library, which every .NET version accepts at a lower version.
        AssemblyNameReference core = module.AssemblyReferences.FirstOrDefault(r => r.Name == "System.Private.CoreLib")
            ?? new AssemblyNameReference("System.Private.CoreLib", new Version(4, 0, 0, 0)) { PublicKeyToken = [0x7c, 0xec, 0x85, 0xd7, 0xbe, 0xa7, 0x79, 0x8e] };
        if (!module.AssemblyReferences.Contains(core))
        {
            module.AssemblyReferences.Add(core);
        }

        var open = new TypeReference("System.Threading", "AsyncLocal`1", module, core);
        open.GenericParameters.Add(new GenericParameter(open));
        var stateType = new GenericInstanceType(open);
        stateType.GenericArguments.Add(value);

        var helper = new TypeDefinition(HelperNamespace, HelperName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class, module.TypeSystem.Object);
        var state = new FieldDefinition("s_state", FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly, stateType);
        helper.Fields.Add(state);
        var initialize = new MethodDefinition(".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            module.TypeSystem.Void);
        ILProcessor il = initialize.Body.GetILProcessor();
        il.Emit(OpCodes.Newobj, StateMethod(module, stateType, ".ctor"));
        il.Emit(OpCodes.Stsfld, state);
        il.Emit(OpCodes.Ret);
        helper.Methods.Add(initialize);
        module.Types.Add(helper);
        return (helper, state, stateType);
    }

    private static MethodReference StateMethod(ModuleDefinition module, GenericInstanceType stateType, string name)
    {
        GenericParameter value = stateType.ElementType.GenericParameters[0];
        var method = new MethodReference(name, name == "get_Value" ? value : module.TypeSystem.Void, stateType) { HasThis = true };
        if (name == "set_Value")
        {
            method.Parameters.Add(new ParameterDefinition(value));
        }

        return method;
    }

    private static IEnumerable<TypeDefinition> WithNested(TypeDefinition type) =>
        [type, .. type.NestedTypes.SelectMany(WithNested)];
}

/// <summary>What <see cref="PropertyTestInputs.Fix"/> did.</summary>
/// <param name="Fixed">The libraries that now generate the same inputs in every run.</param>
/// <param name="Unsupported">Libraries that are there but could not be rewritten: their tests still use random inputs.</param>
public sealed record PropertyTestInputsResult(IReadOnlyList<string> Fixed, IReadOnlyList<string> Unsupported);
