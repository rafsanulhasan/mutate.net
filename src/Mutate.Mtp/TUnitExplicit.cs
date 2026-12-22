using Mono.Cecil;

namespace MutateNet.Mtp;

/// <summary>
/// Finds TUnit tests marked <c>[Explicit]</c>. TUnit leaves them out of a normal run but discovers them like any other
/// test, without saying so, and runs one that is asked for by its id, as every run here does. So the attribute is read
/// from the test assembly.
/// </summary>
internal static class TUnitExplicit
{
    private const string ExplicitAttribute = "TUnit.Core.ExplicitAttribute";
    private const string CoreAssembly = "TUnit.Core";

    /// <summary>The tests a normal run of <paramref name="testApplication"/> runs; all of them when it does not use TUnit.</summary>
    public static IReadOnlyList<DiscoveredTest> Exclude(string testApplication, IReadOnlyList<DiscoveredTest> tests)
    {
        string assembly = Path.ChangeExtension(testApplication, ".dll");
        string directory = Path.GetDirectoryName(Path.GetFullPath(assembly))!;
        if (!File.Exists(assembly) || !File.Exists(Path.Combine(directory, CoreAssembly + ".dll")))
        {
            return tests;
        }

        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(directory);
        try
        {
            using ModuleDefinition main = ModuleDefinition.ReadModule(assembly, new ReaderParameters { AssemblyResolver = resolver });
            ModuleDefinition[] modules = [main, .. TestLibraries(main, directory)];
            return [.. tests.Where(t => !IsExplicit(modules, t))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return tests;
        }
    }

    // TUnit also runs the tests of the libraries a test project references.
    private static IEnumerable<ModuleDefinition> TestLibraries(ModuleDefinition main, string directory) =>
        main.AssemblyReferences
            .Where(r => r.Name != CoreAssembly && !r.Name.StartsWith("TUnit.", StringComparison.Ordinal) && File.Exists(Path.Combine(directory, r.Name + ".dll")))
            .Select(r => main.AssemblyResolver.Resolve(r).MainModule)
            .Where(m => m.AssemblyReferences.Any(r => r.Name == CoreAssembly));

    private static bool IsExplicit(ModuleDefinition[] modules, DiscoveredTest test)
    {
        if (test.ClassName is null || test.MethodName is null)
        {
            return false;
        }

        string name = test.ClassName.Replace('+', '/');
        TypeDefinition? type = modules.Select(m => m.GetType(name)).FirstOrDefault(t => t is not null);
        // The attribute is inherited, by classes and by overriding methods.
        for (; type is not null; type = BaseOf(type))
        {
            if (HasAttribute(type) || IsExplicit(type, test))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExplicit(TypeDefinition type, DiscoveredTest test)
    {
        MethodDefinition[] overloads = [.. type.Methods.Where(m => m.Name == test.MethodName)];
        if (overloads.Length > 1 && overloads.FirstOrDefault(m => Signature(m) == test.MethodSignature) is { } exact)
        {
            return HasAttribute(exact);
        }

        return overloads.Length > 0 && overloads.All(HasAttribute);
    }

    private static string Signature(MethodDefinition method) =>
        method.HasParameters ? $"{method.Name}({string.Join(',', method.Parameters.Select(p => p.ParameterType.FullName))})" : method.Name;

    private static TypeDefinition? BaseOf(TypeDefinition type)
    {
        try
        {
            return type.BaseType is null or { FullName: "System.Object" } ? null : type.BaseType.Resolve();
        }
        catch (AssemblyResolutionException)
        {
            return null;
        }
    }

    private static bool HasAttribute(ICustomAttributeProvider member) =>
        member.HasCustomAttributes && member.CustomAttributes.Any(a => a.AttributeType.FullName == ExplicitAttribute);
}
