using System.Collections.Concurrent;
using System.Xml.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Mtp;

/// <summary>
/// Makes NUnit look for tests only in the classes and methods a run request needs, with a setting that its adapter has for that
/// (<c>PreFilter</c>). NUnit finds every test of the assembly again for each request, and calls the source of every test case for it: 60 ms
/// on a suite of 2,400 tests, and 3 ms with this.
/// </summary>
/// <remarks>
/// The setting alone misses a test whose name is not that of its method, such as one with <c>SetName</c>. So the filter in the
/// sandbox's copy of <c>nunit.framework.dll</c> is rewritten: it takes every method of a class when the name it looks for is not one of
/// them. A test that is not found all the same is asked for without the setting, and always from then on.
/// </remarks>
internal sealed class NUnitSelection
{
    /// <summary>The assembly that every NUnit test project has.</summary>
    public const string FileName = "nunit.framework.dll";
    private const string Section = "NUnit";
    private const string Setting = "PreFilter";
    private const string FilterType = "NUnit.Framework.Internal.PreFilter";

    // Instance | Static | Public | NonPublic | FlattenHierarchy
    private const int AnyMethod = 4 | 8 | 16 | 32 | 64;

    // NUnit compares each name with every other, so finding all tests costs less from some number on.
    private const int MostTests = 200;

    private readonly ConcurrentDictionary<string, bool> _notFound = new(StringComparer.Ordinal);

    /// <summary>Rewrites NUnit in <paramref name="directory"/>. False when it is not there or its code is not as expected.</summary>
    public static bool Enable(string directory)
    {
        string path = Path.Combine(directory, FileName);
        return File.Exists(path) && SandboxAssembly.TryRewrite(path, Rewrite);
    }

    /// <summary>The settings of a run request with the filter on.</summary>
    public static string With(string runSettings)
    {
        XElement root = XElement.Parse(runSettings);
        if (root.Element(Section) is not { } section)
        {
            section = new XElement(Section);
            root.Add(section);
        }

        section.Elements(Setting).Remove();
        section.Add(new XElement(Setting, "true"));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Whether the filter can be on in a request for these tests.</summary>
    public bool Finds(IReadOnlyCollection<string> testIds) => testIds.Count <= MostTests && (_notFound.IsEmpty || !testIds.Any(_notFound.ContainsKey));

    /// <summary>These tests were not found with the filter.</summary>
    public void Missed(IEnumerable<string> testIds)
    {
        foreach (string id in testIds)
        {
            _notFound.TryAdd(id, true);
        }
    }

    // bool IsMatch(Type type, MethodInfo method): whether the method of the class can hold one of the tests.
    private static bool Rewrite(ModuleDefinition module)
    {
        TypeDefinition? filter = module.GetType(FilterType);
        MethodDefinition? match = filter?.Methods.SingleOrDefault(m => m is { Name: "IsMatch", HasBody: true, Parameters: [{ ParameterType.FullName: "System.Type" }, { ParameterType.FullName: "System.Reflection.MethodInfo" }] });
        FieldDefinition? list = filter?.Fields.SingleOrDefault(f => f.FieldType is GenericInstanceType { ElementType.FullName: "System.Collections.Generic.List`1", GenericArguments: [TypeDefinition] });
        TypeDefinition? element = (list?.FieldType as GenericInstanceType)?.GenericArguments[0] as TypeDefinition;
        FieldDefinition? className = element?.Fields.SingleOrDefault(f => f.Name == "ClassName");
        FieldDefinition? methodName = element?.Fields.SingleOrDefault(f => f.Name == "MethodName");
        if (filter is null || match is null || list is null || className is null || methodName is null)
        {
            return false;
        }

        // The method keeps its body under another name, and the new one asks it first.
        var exact = new MethodDefinition("IsExactMatch", MethodAttributes.Private | MethodAttributes.HideBySig, match.ReturnType) { Body = match.Body };
        foreach (ParameterDefinition parameter in match.Parameters)
        {
            exact.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, parameter.ParameterType));
        }

        foreach (Instruction instruction in exact.Body.Instructions)
        {
            if (instruction.Operand is ParameterDefinition { Index: >= 0 and var index } used && used != exact.Body.ThisParameter)
            {
                instruction.Operand = exact.Parameters[index];
            }
        }

        filter.Methods.Add(exact);
        WriteBody(module, match, exact, list, className, methodName);
        return true;
    }

    private static void WriteBody(ModuleDefinition module, MethodDefinition match, MethodDefinition exact, FieldDefinition list, FieldDefinition className, FieldDefinition methodName)
    {
        // if (IsExactMatch(type, method)) return true;
        // for (int i = 0; i < _filters.Count; i++)
        //     if (_filters[i].ClassName == type.FullName && type.GetMember(_filters[i].MethodName, any).Length == 0) return true;
        // return false;
        TypeSystem system = module.TypeSystem;
        TypeReference type = match.Parameters[0].ParameterType;
        var listType = (GenericInstanceType)list.FieldType;
        var count = new MethodReference("get_Count", system.Int32, listType) { HasThis = true };
        var item = new MethodReference("get_Item", listType.ElementType.GenericParameters[0], listType) { HasThis = true, Parameters = { new ParameterDefinition(system.Int32) } };
        var fullName = new MethodReference("get_FullName", system.String, type) { HasThis = true };
        var flags = new TypeReference("System.Reflection", "BindingFlags", module, type.Scope, valueType: true);
        var members = new ArrayType(new TypeReference("System.Reflection", "MemberInfo", module, type.Scope));
        var getMember = new MethodReference("GetMember", members, type) { HasThis = true, Parameters = { new ParameterDefinition(system.String), new ParameterDefinition(flags) } };
        var equal = new MethodReference("op_Equality", system.Boolean, system.String) { Parameters = { new ParameterDefinition(system.String), new ParameterDefinition(system.String) } };

        var body = new MethodBody(match) { InitLocals = true };
        match.Body = body;
        var i = new VariableDefinition(system.Int32);
        body.Variables.Add(i);
        ILProcessor il = body.GetILProcessor();
        Instruction yes = il.Create(OpCodes.Ldc_I4_1);
        Instruction test = il.Create(OpCodes.Ldloc, i);
        Instruction next = il.Create(OpCodes.Ldloc, i);
        Instruction loop = il.Create(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, exact);
        il.Emit(OpCodes.Brtrue, yes);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, i);
        il.Emit(OpCodes.Br, test);
        il.Append(loop);
        Element(className);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, fullName);
        il.Emit(OpCodes.Call, equal);
        il.Emit(OpCodes.Brfalse, next);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_0);
        Element(methodName);
        il.Emit(OpCodes.Ldc_I4, AnyMethod);
        il.Emit(OpCodes.Callvirt, getMember);
        il.Emit(OpCodes.Ldlen);
        il.Emit(OpCodes.Brfalse, yes);
        il.Append(next);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, i);
        il.Append(test);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, list);
        il.Emit(OpCodes.Callvirt, count);
        il.Emit(OpCodes.Blt, loop);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        il.Append(yes);
        il.Emit(OpCodes.Ret);

        // The object that holds the list is on the stack.
        void Element(FieldDefinition field)
        {
            il.Emit(OpCodes.Ldfld, list);
            il.Emit(OpCodes.Ldloc, i);
            il.Emit(OpCodes.Callvirt, item);
            il.Emit(OpCodes.Ldfld, field);
        }
    }
}
