using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.Cli.Tests;

/// <summary>Writes small test assemblies.</summary>
internal static class TestAssembly
{
    /// <summary>
    /// A library with the given references and a class Tests. Its method Plain does nothing; Rule, when there is a reference
    /// to NetArchTest.Rules, uses a type of it.
    /// </summary>
    public static string Write(string folder, string name, string[] references)
    {
        using ModuleDefinition module = ModuleDefinition.CreateModule(name, ModuleKind.Dll);
        var type = new TypeDefinition("", "Tests", TypeAttributes.Public | TypeAttributes.Class, module.TypeSystem.Object);
        module.Types.Add(type);
        AddMethod("Plain", null);
        foreach (string reference in references)
        {
            var scope = new AssemblyNameReference(reference, new Version(1, 0));
            module.AssemblyReferences.Add(scope);
            if (reference == "NetArchTest.Rules")
            {
                AddMethod("Rule", new TypeReference("NetArchTest.Rules", "Types", module, scope));
            }
        }

        string path = Path.Combine(folder, name + ".dll");
        module.Write(path);
        return path;

        void AddMethod(string methodName, TypeReference? used)
        {
            var method = new MethodDefinition(methodName, MethodAttributes.Public, module.TypeSystem.Void);
            ILProcessor il = method.Body.GetILProcessor();
            if (used is not null)
            {
                il.Emit(OpCodes.Ldtoken, used);
                il.Emit(OpCodes.Pop);
            }

            il.Emit(OpCodes.Ret);
            type.Methods.Add(method);
        }
    }
}
