using System.Reflection;
using System.Runtime.CompilerServices;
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
            .Where(p => (Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) && Path.GetFileName(p) != "System.Reactive.dll") || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll" or "Microsoft.CSharp.dll")
            .Select(p => MetadataReference.CreateFromFile(p))]);

    /// <summary>Compiles a source. <paramref name="libraries"/> holds a type of each package the source uses.</summary>
    public static CSharpCompilation Compile(string source, string path = "src/Sample.cs", string[]? preprocessorSymbols = null, bool allowUnsafe = false, OptimizationLevel optimization = OptimizationLevel.Debug, LanguageVersion language = LanguageVersion.Preview, OutputKind output = OutputKind.DynamicallyLinkedLibrary, Type[]? libraries = null) =>
        Compile([(source, path)], preprocessorSymbols, allowUnsafe, optimization, language, output, libraries);

    public static CSharpCompilation Compile(IEnumerable<(string Source, string Path)> files, string[]? preprocessorSymbols = null, bool allowUnsafe = false, OptimizationLevel optimization = OptimizationLevel.Debug, LanguageVersion language = LanguageVersion.Preview, OutputKind output = OutputKind.DynamicallyLinkedLibrary, Type[]? libraries = null, IEnumerable<MetadataReference>? references = null)
    {
        var parseOptions = new CSharpParseOptions(language, preprocessorSymbols: preprocessorSymbols);
        var compilation = CSharpCompilation.Create(
            "Sample" + Guid.NewGuid().ToString("N"),
            [.. files.Select(f => CSharpSyntaxTree.ParseText(f.Source, parseOptions, f.Path, System.Text.Encoding.UTF8))],
            [.. s_references.Value, .. references ?? [], .. (libraries ?? []).Select(type => MetadataReference.CreateFromFile(type.Assembly.Location))],
            new CSharpCompilationOptions(output, nullableContextOptions: language < LanguageVersion.CSharp8 ? NullableContextOptions.Disable : NullableContextOptions.Enable, optimizationLevel: optimization, allowUnsafe: allowUnsafe));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "The test source does not compile: " + string.Join(Environment.NewLine, errors));
        return compilation;
    }

    private static readonly ConditionalWeakTable<CSharpMutationResult, byte[]> s_assemblies = new();

    /// <summary>Mutates and emits (emitting is when compile errors are rolled back), keeping the assembly for <see cref="Load"/>.</summary>
    public static CSharpMutationResult Mutate(string source, MutationFilter? filter = null, string[]? preprocessorSymbols = null) =>
        Mutate(Compile(source, preprocessorSymbols: preprocessorSymbols), new CSharpMutationOptions { ProjectDirectory = null, Filter = filter ?? MutationFilter.All });

    /// <summary>Mutates and emits a compilation with the given options (IL mutation included).</summary>
    public static CSharpMutationResult Mutate(CSharpCompilation compilation, CSharpMutationOptions options)
    {
        CSharpMutationResult result = MutationEngine.Mutate(compilation, options, cancellationToken: TestContext.Current.CancellationToken);
        using var pe = new MemoryStream();
        if (MutationEngine.Emit(result, pe, null, TestContext.Current.CancellationToken).Success)
        {
            s_assemblies.Add(result, pe.ToArray());
        }

        return result;
    }

    /// <summary>What the comments of a compilation's files leave out.</summary>
    public static MutantExclusions Comments(CSharpCompilation compilation) =>
        new(compilation.SyntaxTrees.SelectMany(t => SuppressionComments.Read(new FileFilter(null, MutationFilter.All).RelativePath(t), t.ToString()).Exclusions));

    public static MutatedAssembly Load(CSharpMutationResult result)
    {
        Assert.True(s_assemblies.TryGetValue(result, out byte[]? bytes), "The mutated assembly does not compile: " + string.Join(Environment.NewLine, result.UnresolvedErrors));
        using var pe = new MemoryStream(bytes);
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

    public bool AttachControlFile(string path) => (bool)_control.GetMethod("AttachControlFile")!.Invoke(null, [path])!;

    public int Active => (int)_control.GetProperty("Active")!.GetValue(null)!;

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
