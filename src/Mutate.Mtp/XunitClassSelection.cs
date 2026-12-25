using System.Collections.Concurrent;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp;

/// <summary>
/// Makes xUnit v3 look for tests only in the classes a run request needs, by rewriting the copy of its assembly in the
/// sandbox (never the original).
/// </summary>
/// <remarks>
/// <para>
/// xUnit finds every test of the assembly again for each request, reading the attributes of each method and the data of each
/// theory, and then runs the few that were asked for. On a suite of 252 tests that is three quarters of a request.
/// </para>
/// <para>
/// The rewritten <c>XunitTestFrameworkDiscoverer.GetExportedTypes</c>, which is the same in every xUnit v3 version so
/// far, returns the classes named in a file next to the host's control page. Without that file, with an empty one, or when a
/// name in it is not found, it returns every class as before. Tests are still found anew for each request, so no test
/// object lives longer than its run.
/// </para>
/// </remarks>
internal sealed class XunitClassSelection
{
    /// <summary>The environment variable that names a host's file.</summary>
    public const string EnvironmentVariable = "MUTATE_TEST_CLASSES_FILE";

    private const string FileName = "xunit.v3.core.dll";

    private readonly ConcurrentDictionary<string, string> _classes = new(StringComparer.Ordinal);

    /// <summary>The file of the host with the control page at <paramref name="pagePath"/>.</summary>
    public static string FileFor(string pagePath) => pagePath + ".classes";

    /// <summary>Rewrites xUnit in <paramref name="directory"/>. False when it is not there or its code is not as expected.</summary>
    public static bool Enable(string directory)
    {
        string path = Path.Combine(directory, FileName);
        return File.Exists(path) && SandboxAssembly.TryRewrite(path, Rewrite);
    }

    /// <summary>Remembers the class of each test.</summary>
    public void Learn(IEnumerable<DiscoveredTest> tests)
    {
        foreach (DiscoveredTest test in tests)
        {
            if (test.ClassName is { } name)
            {
                _classes[test.Id] = name;
            }
        }
    }

    /// <summary>From now on every class is searched when one of these tests is requested.</summary>
    public void Forget(IEnumerable<string> testIds)
    {
        foreach (string id in testIds)
        {
            _classes.TryRemove(id, out _);
        }
    }

    /// <summary>What the host's file has to hold for a request: the classes of the tests, one per line; empty when one is not known.</summary>
    public string ClassesOf(IEnumerable<string> testIds)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string id in testIds)
        {
            if (!_classes.TryGetValue(id, out string? name))
            {
                return "";
            }

            names.Add(name);
        }

        return string.Join('\n', names);
    }

    private static bool Rewrite(ModuleDefinition module)
    {
        MethodDefinition? method = module.GetType("Xunit.v3.XunitTestFrameworkDiscoverer")?.Methods.FirstOrDefault(m => m is { Name: "GetExportedTypes", HasParameters: false, HasBody: true });
        // return TestAssembly.Assembly.GetExportedTypes();
        Instruction? call = method?.Body.Instructions.SingleOrDefault(i => i.Operand is MethodReference { Name: "GetExportedTypes", DeclaringType.FullName: "System.Reflection.Assembly" });
        if (method is null || call is null)
        {
            return false;
        }

        call.OpCode = OpCodes.Call;
        call.Operand = AddHelper(module, (MethodReference)call.Operand);
        return true;
    }

    /// <summary>Adds <c>static Type[] Of(Assembly assembly)</c>, which stands in for <paramref name="getExportedTypes"/>.</summary>
    private static MethodDefinition AddHelper(ModuleDefinition module, MethodReference getExportedTypes)
    {
        // string path = Environment.GetEnvironmentVariable("...");
        // if (!File.Exists(path)) return assembly.GetExportedTypes();
        // string[] names = File.ReadAllLines(path);
        // if (names.Length == 0) return assembly.GetExportedTypes();
        // var types = new Type[names.Length];
        // int i = 0;
        // do { if ((types[i] = assembly.GetType(names[i])) == null) return assembly.GetExportedTypes(); } while (++i < names.Length);
        // return types;
        TypeSystem system = module.TypeSystem;
        TypeReference assembly = getExportedTypes.DeclaringType;
        TypeReference type = ((ArrayType)getExportedTypes.ReturnType).ElementType;
        IMetadataScope core = type.Scope;
        var environment = new TypeReference("System", "Environment", module, core);
        // System.Runtime, which packages for .NET refer to, forwards both to where they are.
        var file = new TypeReference("System.IO", "File", module, core);
        var strings = new ArrayType(system.String);
        var types = new ArrayType(type);

        var helper = new TypeDefinition("MutateNet.Runtime", "SelectedClasses", TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class, system.Object);
        var of = new MethodDefinition("Of", MethodAttributes.Public | MethodAttributes.Static, types);
        of.Parameters.Add(new ParameterDefinition(assembly));
        of.Body.InitLocals = true;
        foreach (TypeReference local in (TypeReference[])[system.String, strings, types, system.Int32, type])
        {
            of.Body.Variables.Add(new VariableDefinition(local));
        }

        ILProcessor il = of.Body.GetILProcessor();
        Instruction all = il.Create(OpCodes.Ldarg_0);
        Instruction next = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, EnvironmentVariable);
        il.Emit(OpCodes.Call, Static(environment, "GetEnvironmentVariable", system.String));
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Call, Static(file, "Exists", system.Boolean));
        il.Emit(OpCodes.Brfalse, all);
        il.Emit(OpCodes.Ldloc_0);
        il.Emit(OpCodes.Call, Static(file, "ReadAllLines", strings));
        il.Emit(OpCodes.Stloc_1);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Brfalse, all);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Newarr, type);
        il.Emit(OpCodes.Stloc_2);
        il.Append(next);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Ldelem_Ref);
        var getType = new MethodReference("GetType", type, assembly) { HasThis = true };
        getType.Parameters.Add(new ParameterDefinition(system.String));
        il.Emit(OpCodes.Callvirt, getType);
        il.Emit(OpCodes.Stloc_S, of.Body.Variables[4]);
        il.Emit(OpCodes.Ldloc_S, of.Body.Variables[4]);
        il.Emit(OpCodes.Brfalse, all);
        il.Emit(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Ldloc_S, of.Body.Variables[4]);
        il.Emit(OpCodes.Stelem_Ref);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc_3);
        il.Emit(OpCodes.Ldloc_3);
        il.Emit(OpCodes.Ldloc_1);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Blt, next);
        il.Emit(OpCodes.Ldloc_2);
        il.Emit(OpCodes.Ret);
        il.Append(all);
        il.Emit(OpCodes.Callvirt, getExportedTypes);
        il.Emit(OpCodes.Ret);
        helper.Methods.Add(of);
        module.Types.Add(helper);
        return of;

        MethodReference Static(TypeReference declaring, string name, TypeReference result) =>
            new(name, result, declaring) { Parameters = { new ParameterDefinition(system.String) } };
    }
}
