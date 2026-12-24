using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.CSharp.Architecture;

/// <summary>
/// The methods of a test assembly that use an architecture test library (NetArchTest, ArchUnitNET), directly or through
/// other code of the assembly: helper methods, the constructors and fields of their class, fixtures. Such tests read
/// compiled assemblies, so they run against the original one instead of the one that holds the mutants.
/// </summary>
public sealed class ArchitectureTests
{
    private readonly HashSet<string> _methods;

    private ArchitectureTests(HashSet<string> methods) => _methods = methods;

    /// <summary>No architecture test.</summary>
    public static ArchitectureTests None { get; } = new([]);

    /// <summary>True when no method uses such a library.</summary>
    public bool IsEmpty => _methods.Count == 0;

    /// <summary>True when the test <paramref name="fullyQualifiedName"/> (type and method; arguments are ignored) is an architecture test.</summary>
    public bool Contains(string fullyQualifiedName)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedName);
        if (_methods.Contains(Normalize(fullyQualifiedName)))
        {
            return true;
        }

        // An F# test can have a ( in its own name, so any of them can start the arguments.
        for (int arguments = fullyQualifiedName.IndexOf('('); arguments >= 0; arguments = fullyQualifiedName.IndexOf('(', arguments + 1))
        {
            if (_methods.Contains(Normalize(fullyQualifiedName[..arguments])))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads a built test assembly. One that cannot be read has no architecture tests.</summary>
    public static ArchitectureTests Find(string testAssemblyPath)
    {
        try
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(testAssemblyPath);
            return module.AssemblyReferences.Any(IsLibrary) ? new ArchitectureTests(FindMethods(module)) : None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return None;
        }
    }

    // NetArchTest.eNhancedEdition's assembly is NetArchTest.Rules too.
    private static bool IsLibrary(IMetadataScope? scope) =>
        scope?.Name is { } name && (name.StartsWith("NetArchTest", StringComparison.Ordinal) || name.StartsWith("ArchUnitNET", StringComparison.Ordinal));

    // Nested types are Outer/Inner in Cecil, Outer+Inner in reflection.
    private static string Normalize(string name) => name.Replace('/', '.').Replace('+', '.');

    private static HashSet<string> FindMethods(ModuleDefinition module)
    {
        TypeDefinition[] types = [.. module.GetTypes()];
        var callers = new Dictionary<MethodDefinition, List<MethodDefinition>>();
        var reached = new HashSet<MethodDefinition>();
        var queue = new Queue<MethodDefinition>();
        foreach (MethodDefinition method in types.SelectMany(t => t.Methods))
        {
            HashSet<MethodDefinition> all = Uses(method, out bool uses);
            foreach (MethodDefinition used in all)
            {
                if (!callers.TryGetValue(used, out List<MethodDefinition>? list))
                {
                    callers[used] = list = [];
                }

                list.Add(method);
            }

            if (uses && reached.Add(method))
            {
                queue.Enqueue(method);
            }
        }

        while (queue.TryDequeue(out MethodDefinition? method))
        {
            foreach (MethodDefinition caller in callers.GetValueOrDefault(method) ?? [])
            {
                if (reached.Add(caller))
                {
                    queue.Enqueue(caller);
                }
            }
        }

        // A framework names an inherited test by the class it runs in.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (TypeDefinition type in types)
        {
            var chain = new List<TypeDefinition>();
            for (TypeDefinition? current = type; current is not null; current = Definition(current.BaseType))
            {
                chain.Add(current);
            }

            // Every test of a class runs its constructors. A static one runs for a test that uses a static field.
            bool constructed = chain.Any(t => t.Methods.Any(m => m.IsConstructor && !m.IsStatic && reached.Contains(m)));
            foreach (MethodDefinition method in chain.SelectMany(t => t.Methods).Where(m => !m.IsConstructor && (constructed || reached.Contains(m))))
            {
                names.Add(Normalize($"{type.FullName}.{method.Name}"));
            }
        }

        return names;
    }

    /// <summary>The methods of the module that run when <paramref name="method"/> does; <paramref name="library"/> is set when it uses a library itself.</summary>
    private static HashSet<MethodDefinition> Uses(MethodDefinition method, out bool library)
    {
        var used = new HashSet<MethodDefinition>();
        bool found = false;

        void Type(TypeReference? type, bool constructed)
        {
            foreach (TypeReference part in TypeParts.Of(type))
            {
                found |= IsLibrary(part.Scope);
                if (constructed && part is TypeDefinition definition && definition != method.DeclaringType)
                {
                    // A state machine's or closure's own code, or a fixture the framework creates.
                    used.UnionWith(definition.Methods.Where(m => m.IsConstructor || definition.Name.StartsWith('<')));
                }
            }
        }

        if (!method.IsConstructor)
        {
            used.UnionWith(method.DeclaringType.Methods.Where(m => m.IsConstructor && !m.IsStatic));
        }

        foreach (ParameterDefinition parameter in method.Parameters)
        {
            Type(parameter.ParameterType, constructed: method.IsConstructor);
        }

        if (method.HasBody)
        {
            foreach (VariableDefinition variable in method.Body.Variables)
            {
                Type(variable.VariableType, constructed: variable.VariableType.Name.StartsWith('<'));
            }

            foreach (Instruction instruction in method.Body.Instructions)
            {
                switch (instruction.Operand)
                {
                    case MethodReference call:
                        // An iterator is only constructed: no variable holds it.
                        Type(call.DeclaringType, constructed: instruction.OpCode.Code == Code.Newobj && call.DeclaringType.Name.StartsWith('<'));
                        Type(call.ReturnType, constructed: false);
                        if (Definition(call.DeclaringType) is { } owner)
                        {
                            MethodReference element = call.GetElementMethod();
                            used.UnionWith(owner.Methods.Where(m => m.Name == element.Name && m.Parameters.Count == element.Parameters.Count));
                            used.UnionWith(owner.Methods.Where(m => m.IsConstructor && m.IsStatic));
                        }

                        break;
                    case FieldReference field:
                        Type(field.DeclaringType, constructed: false);
                        Type(field.FieldType, constructed: false);
                        if (Definition(field.DeclaringType) is { } holder)
                        {
                            used.UnionWith(holder.Methods.Where(m => m.IsConstructor && m.IsStatic));
                        }

                        break;
                    case TypeReference type:
                        Type(type, constructed: false);
                        break;
                }
            }
        }

        library = found;
        return used;
    }

    // A type of the module itself is read as its definition, not as a reference.
    private static TypeDefinition? Definition(TypeReference? type) => type?.GetElementType() as TypeDefinition;
}

/// <summary>Takes a type reference apart: the type itself, its generic arguments, its element types.</summary>
internal static class TypeParts
{
    public static IEnumerable<TypeReference> Of(TypeReference? type)
    {
        while (type is not null)
        {
            if (type is GenericInstanceType generic)
            {
                foreach (TypeReference part in generic.GenericArguments.SelectMany(Of))
                {
                    yield return part;
                }
            }

            if (type is not TypeSpecification specification)
            {
                yield return type;
                yield break;
            }

            type = specification.ElementType;
        }
    }
}
