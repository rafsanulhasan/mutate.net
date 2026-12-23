using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MutateNet.CSharp.Architecture;

/// <summary>What the architecture mutators need to know about the original assembly: its types, what each uses, and the assemblies around it.</summary>
internal sealed class AssemblyModel : IDisposable
{
    private readonly Dictionary<TypeDefinition, HashSet<TypeDefinition>> _uses = [];
    private readonly HashSet<string> _usedElsewhere = new(StringComparer.Ordinal);

    private AssemblyModel(ModuleDefinition module) => Module = module;

    public ModuleDefinition Module { get; }

    /// <summary>The hand-written looking top-level types: no compiler-generated ones.</summary>
    public IReadOnlyList<TypeDefinition> Types { get; private set; } = [];

    /// <summary>Other projects of the solution whose assembly is in the test output, that neither use this one nor are used by it.</summary>
    public IReadOnlyList<ModuleDefinition> Siblings { get; private set; } = [];

    /// <summary>Projects of the solution that use this one, directly or not. Test projects are left out.</summary>
    public IReadOnlyList<ModuleDefinition> Dependents { get; private set; } = [];

    /// <summary>Package assemblies that other projects of the solution use and this one does not.</summary>
    public IReadOnlyList<ModuleDefinition> Packages { get; private set; } = [];

    /// <summary>
    /// Reads the assembly at <paramref name="assemblyPath"/> and those beside it. <paramref name="testApplications"/> are the
    /// test projects' assemblies; only the output of the one <paramref name="assemblyPath"/> is in is looked at.
    /// </summary>
    public static AssemblyModel Read(string assemblyPath, IReadOnlyList<string> testApplications)
    {
        string directory = Path.GetDirectoryName(assemblyPath)!;
        var model = new AssemblyModel(ModuleDefinition.ReadModule(assemblyPath, new ReaderParameters { InMemory = true }));
        model.Types = [.. model.Module.Types.Where(t => t.Name != "<Module>" && !t.Name.Contains('<', StringComparison.Ordinal))];
        foreach (TypeDefinition type in model.Types)
        {
            var used = new HashSet<TypeDefinition>();
            foreach (TypeReference reference in References(type))
            {
                if (Outermost(reference, model.Module) is { } target && target != type && !target.Name.Contains('<', StringComparison.Ordinal))
                {
                    used.Add(target);
                }
            }

            model._uses[type] = used;
        }

        model.ReadNeighbours(directory, [.. testApplications.Select(t => Path.GetFileNameWithoutExtension(t))]);
        return model;
    }

    /// <summary>The types of the assembly that <paramref name="type"/> (with its nested types) uses.</summary>
    public IReadOnlySet<TypeDefinition> UsedBy(TypeDefinition type) => _uses[type];

    /// <summary>True when another assembly of the test output refers to the type by name, so that renaming it would break that code.</summary>
    public bool IsUsedElsewhere(TypeDefinition type) => _usedElsewhere.Contains(type.FullName);

    public void Dispose()
    {
        Module.Dispose();
        foreach (ModuleDefinition module in (IEnumerable<ModuleDefinition>)[.. Siblings, .. Dependents, .. Packages])
        {
            module.Dispose();
        }
    }

    private void ReadNeighbours(string directory, HashSet<string> testAssemblies)
    {
        string self = Module.Assembly.Name.Name;
        HashSet<string> projects = ProjectAssemblies(directory, testAssemblies);
        var modules = new Dictionary<string, ModuleDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal))
        {
            try
            {
                ModuleDefinition module = ModuleDefinition.ReadModule(file, new ReaderParameters { InMemory = true });
                if (module.Assembly is null || !modules.TryAdd(module.Assembly.Name.Name, module))
                {
                    module.Dispose();
                }
            }
            catch (BadImageFormatException)
            {
                // A native library.
            }
        }

        foreach (ModuleDefinition module in modules.Values.Where(m => Uses(m, self)))
        {
            _usedElsewhere.UnionWith(module.GetTypeReferences().Where(t => t.Scope.Name == self).Select(t => t.FullName));
        }

        HashSet<string> Closure(string start, Func<string, IEnumerable<string>> next)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>([start]);
            while (queue.TryDequeue(out string? name))
            {
                foreach (string other in next(name).Where(seen.Add))
                {
                    queue.Enqueue(other);
                }
            }

            seen.Remove(start);
            return seen;
        }

        HashSet<string> below = Closure(self, name => modules.TryGetValue(name, out ModuleDefinition? m) ? m.AssemblyReferences.Select(r => r.Name) : []);
        HashSet<string> above = Closure(self, name => modules.Where(m => Uses(m.Value, name)).Select(m => m.Key));

        // A test helper project uses the test framework; it is no part of the design.
        string[] production = [.. projects.Where(p => modules.ContainsKey(p) && !p.Equals(self, StringComparison.OrdinalIgnoreCase)
            && !testAssemblies.Contains(p) && !testAssemblies.Any(t => modules.TryGetValue(p, out ModuleDefinition? m) && Uses(m, t))
            && !modules[p].AssemblyReferences.Any(r => IsTestFramework(r.Name))).Order(StringComparer.Ordinal)];
        Siblings = [.. production.Where(p => !below.Contains(p) && !above.Contains(p)).Select(p => modules[p])];
        Dependents = [.. production.Where(above.Contains).Select(p => modules[p])];
        Packages = [.. production.SelectMany(p => modules[p].AssemblyReferences.Select(r => r.Name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => modules.ContainsKey(n) && !projects.Contains(n) && !below.Contains(n)).Order(StringComparer.Ordinal).Select(n => modules[n])];

        HashSet<ModuleDefinition> kept = [.. Siblings, .. Dependents, .. Packages];
        foreach (ModuleDefinition module in modules.Values.Where(m => !kept.Contains(m)))
        {
            module.Dispose();
        }
    }

    private static bool Uses(ModuleDefinition module, string assembly) =>
        module.AssemblyReferences.Any(r => r.Name.Equals(assembly, StringComparison.OrdinalIgnoreCase));

    private static bool IsTestFramework(string assembly) =>
        assembly.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
        || assembly.StartsWith("nunit", StringComparison.OrdinalIgnoreCase)
        || assembly.StartsWith("TUnit", StringComparison.Ordinal)
        || assembly.StartsWith("Microsoft.VisualStudio.TestPlatform", StringComparison.Ordinal)
        || assembly.StartsWith("MSTest", StringComparison.Ordinal);

    /// <summary>The assemblies built from projects rather than taken from packages, from the test applications' .deps.json.</summary>
    private static HashSet<string> ProjectAssemblies(string directory, HashSet<string> testAssemblies)
    {
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in testAssemblies.Select(t => Path.Combine(directory, t + ".deps.json")).Where(File.Exists))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
                HashSet<string> libraries = [.. document.RootElement.GetProperty("libraries").EnumerateObject()
                    .Where(l => l.Value.GetProperty("type").GetString() == "project").Select(l => l.Name)];
                foreach (JsonProperty library in document.RootElement.GetProperty("targets").EnumerateObject().SelectMany(t => t.Value.EnumerateObject()).Where(l => libraries.Contains(l.Name)))
                {
                    if (library.Value.TryGetProperty("runtime", out JsonElement runtime))
                    {
                        projects.UnionWith(runtime.EnumerateObject().Select(r => Path.GetFileNameWithoutExtension(r.Name)));
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // Without it only the assembly's own types are used.
            }
        }

        return projects;
    }

    private static TypeDefinition? Outermost(TypeReference reference, ModuleDefinition module)
    {
        while (reference.DeclaringType is { } outer)
        {
            reference = outer;
        }

        return reference as TypeDefinition ?? (reference.Scope == module ? module.GetType(reference.FullName) : null);
    }

    private static IEnumerable<TypeReference> References(TypeDefinition type)
    {
        IEnumerable<TypeReference?> own =
        [
            type.BaseType,
            .. type.Interfaces.Select(i => i.InterfaceType),
            .. type.CustomAttributes.Select(a => a.AttributeType),
            .. type.GenericParameters.SelectMany(p => p.Constraints).Select(c => c.ConstraintType),
            .. type.Fields.Select(f => f.FieldType),
            .. type.Methods.SelectMany(OfMethod),
        ];
        return own.SelectMany(TypeParts.Of).Concat(type.NestedTypes.SelectMany(References));
    }

    private static IEnumerable<TypeReference?> OfMethod(MethodDefinition method)
    {
        yield return method.ReturnType;
        foreach (ParameterDefinition parameter in method.Parameters)
        {
            yield return parameter.ParameterType;
        }

        foreach (CustomAttribute attribute in method.CustomAttributes)
        {
            yield return attribute.AttributeType;
        }

        if (!method.HasBody)
        {
            yield break;
        }

        foreach (VariableDefinition variable in method.Body.Variables)
        {
            yield return variable.VariableType;
        }

        foreach (Instruction instruction in method.Body.Instructions)
        {
            switch (instruction.Operand)
            {
                case TypeReference used:
                    yield return used;
                    break;
                case FieldReference field:
                    yield return field.DeclaringType;
                    yield return field.FieldType;
                    break;
                case MethodReference call:
                    yield return call.DeclaringType;
                    yield return call.ReturnType;
                    foreach (TypeReference argument in call is GenericInstanceMethod generic ? generic.GenericArguments : [])
                    {
                        yield return argument;
                    }

                    break;
            }
        }
    }
}
