using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>Compiles snippets, mutates them and loads the mutated assembly in a collectible context.</summary>
internal static class TestCompiler
{
    private static readonly Lazy<MetadataReference[]> s_references = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
            .Select(p => MetadataReference.CreateFromFile(p))]);

    public static CSharpCompilation Compile(string source, string path = "src/Sample.cs")
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), path);
        var compilation = CSharpCompilation.Create(
            "Sample" + Guid.NewGuid().ToString("N"),
            [tree],
            s_references.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "The test source does not compile: " + string.Join(Environment.NewLine, errors));
        return compilation;
    }

    public static CSharpMutationResult Mutate(string source, MutationFilter? filter = null) =>
        MutationEngine.Mutate(Compile(source), new CSharpMutationOptions { ProjectDirectory = null, Filter = filter ?? MutationFilter.All }, cancellationToken: TestContext.Current.CancellationToken);

    public static MutatedAssembly Load(CSharpMutationResult result)
    {
        using var pe = new MemoryStream();
        var emit = MutationEngine.Emit(result.Compilation, pe, null, TestContext.Current.CancellationToken);
        Assert.True(emit.Success, "The mutated assembly does not compile: " + string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        pe.Position = 0;
        var context = new AssemblyLoadContext("mutated", isCollectible: true);
        return new MutatedAssembly(context, context.LoadFromStream(pe));
    }
}

/// <summary>A loaded mutated assembly; switches mutants through the injected MutantControl.</summary>
internal sealed class MutatedAssembly(AssemblyLoadContext context, Assembly assembly) : IDisposable
{
    private readonly Type _control = assembly.GetType("MutateNet.Runtime.MutantControl", throwOnError: true)!;

    public Assembly Assembly => assembly;

    public void Activate(int id) => _control.GetMethod("SetActive")!.Invoke(null, [id]);

    public void StartCoverage() => _control.GetMethod("StartCoverage")!.Invoke(null, null);

    public int[] StopCoverage() => (int[])_control.GetMethod("StopCoverage")!.Invoke(null, null)!;

    /// <summary>Calls a static method with a mutant active (0 for none).</summary>
    public object? Call(int mutantId, string type, string method, params object?[] args)
    {
        Activate(mutantId);
        try
        {
            return assembly.GetType(type, throwOnError: true)!.GetMethod(method)!.Invoke(null, args);
        }
        finally
        {
            Activate(0);
        }
    }

    public void Dispose() => context.Unload();
}
