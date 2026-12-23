using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Mono.Cecil;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;

namespace MutateNet.Mtp.Tests;

/// <summary>Small assemblies compiled in place of the packages the runner looks into, with only what it looks for.</summary>
internal static class StandIns
{
    /// <summary>Compiles <paramref name="source"/> to <paramref name="path"/>. The assembly refers to the core library as packages do, or to the runtime's own.</summary>
    public static void Compile(string path, string source, bool runtimeCore = false, bool program = false, params string[] references)
    {
        var compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(path),
            [CSharpSyntaxTree.ParseText(source)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references.Select(r => MetadataReference.CreateFromFile(r))],
            new CSharpCompilationOptions(program ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        using var image = new MemoryStream();
        Assert.Empty(compilation.Emit(image).Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        image.Position = 0;
        using var resolver = new DefaultAssemblyResolver();
        foreach (string reference in references)
        {
            resolver.AddSearchDirectory(Path.GetDirectoryName(reference));
        }

        using ModuleDefinition module = ModuleDefinition.ReadModule(image, new ReaderParameters { AssemblyResolver = resolver });
        module.Attributes |= ModuleAttributes.StrongNameSigned;
        if (!runtimeCore)
        {
            AssemblyNameReference core = module.AssemblyReferences.Single(r => r.Name == "System.Private.CoreLib");
            core.Name = "System.Runtime";
            core.Version = new Version(8, 0, 0, 0);
            core.PublicKeyToken = [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];
        }

        module.Write(path);
    }

    /// <summary>A Windows program without anything of .NET in it.</summary>
    public static byte[] NativeProgram()
    {
        var headers = new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage);
        var image = new BlobBuilder();
        new NativePe(headers).Serialize(image);
        return image.ToArray();
    }

    private sealed class NativePe(PEHeaderBuilder header) : PEBuilder(header, null)
    {
        protected override ImmutableArray<Section> CreateSections() => [new Section(".text", SectionCharacteristics.ContainsCode | SectionCharacteristics.MemRead)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var code = new BlobBuilder();
            code.WriteBytes(0xC3, 16);
            return code;
        }

        protected override PEDirectoriesBuilder GetDirectories() => new();
    }

    /// <summary>
    /// Calls static methods without parameters, or with the numbers given, one after another as one test would: what
    /// flows from call to call ends with it.
    /// </summary>
    public static string[] Call(string path, string type, params (string Method, object[] Arguments)[] calls)
    {
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            Type loaded = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(path))).GetType(type, throwOnError: true)!;
            return Task.Run(() => calls
                .Select(c => loaded.GetMethod(c.Method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, c.Arguments)!.ToString()!)
                .ToArray()).GetAwaiter().GetResult();
        }
        finally
        {
            context.Unload();
        }
    }
}

/// <summary>Stand-ins for the property-based testing libraries.</summary>
internal static class PropertyLibraries
{
    /// <summary>
    /// CsCheck as far as its random numbers go. Each method returns its threads and the generator it took. The names only
    /// contain CsCheck's own, or mutate.net would take these tests for ones that use them.
    /// </summary>
    public const string CsCheck = """
        namespace CsCheck
        {
            public sealed class PCG
            {
                static ulong s_clock = 1000;
                readonly string _text;
                static PCG() { }
                public PCG(ulong seed) => _text = "no";
                public PCG(ulong stream, uint seed) => _text = "no";
                public PCG(uint stream, long seed) => _text = "no";
                public PCG(uint stream, ulong seed) => _text = stream + "/" + seed;
                public static PCG ThreadPCG => new PCG(0u, s_clock++);
                public override string ToString() => _text;
            }

            public static class Check
            {
                public static string Sample(int threads) => threads + " " + PCG.ThreadPCG;
                public static string SampleTwice(int threads) { var a = PCG.ThreadPCG; return threads + " " + ReferenceEquals(a, PCG.ThreadPCG) + " " + a; }
                public static string SampleLong(long threads) => threads + " " + PCG.ThreadPCG;
                public static string SampleSize(int size) => size + " " + PCG.ThreadPCG;
                public static string SampleLambda(int threads) { System.Func<string> f = () => threads + " " + PCG.ThreadPCG; return f(); }
                public static string Single(int threads) => threads + " " + PCG.ThreadPCG;
                public static string FasterOne(int threads) => threads + " " + PCG.ThreadPCG;
                public static string SampleParallelOne(int threads) => threads + " " + PCG.ThreadPCG;
                public static string SampleConcurrentOne(int threads) => threads + " " + PCG.ThreadPCG;
                public static string Hash(int threads) => threads + " " + PCG.ThreadPCG;
                public static string InWorker(int threads) => new SampleWorker().Run(threads);
                public static string InDeepWorker(int threads) => new SampleWorker.Inner().Run(threads);
                public static string InOther(int threads) => new Other().Run(threads);
                abstract class Abstract { public abstract void Sample(); }
                class SampleWorker
                {
                    public string Run(int threads) => threads + " " + PCG.ThreadPCG;
                    public class Inner { public string Run(int threads) => threads + " " + PCG.ThreadPCG; }
                }
                class Other { public string Run(int threads) => threads + " " + PCG.ThreadPCG; }
            }
        }
        """;

    public const string FsCheck3 = """
        namespace FsCheck
        {
            public sealed class Rnd
            {
                readonly string _text;
                public Rnd() => _text = "no";
                public Rnd(long seed) => _text = "no";
                public Rnd(ulong seed, ulong gamma) => _text = "no";
                public Rnd(ulong seed) => _text = seed.ToString();
                public override string ToString() => _text;
            }

            public static class Random
            {
                public static Rnd Create(long seed) => new Rnd((ulong)seed);
                public static Rnd Create() => new Rnd((ulong)System.DateTime.Now.Ticks);
                public static Rnd mkStdGen(long seed) => new Rnd((ulong)seed);
                public static string Next() => Create().ToString();
                public static string Given() => Create(5).ToString();
                public static string Clock() => mkStdGen(System.DateTime.Now.Ticks).ToString().Length.ToString();
            }
        }
        """;

    public const string FsCheck2 = """
        namespace FsCheck
        {
            public static class Random
            {
                public static string mkStdGen(string seed) => "no";
                public static string mkStdGen(long seed) => seed.ToString();
                public static string newSeed() => mkStdGen(System.DateTime.Now.Ticks);
            }

            public static class Check
            {
                abstract class Abstract { public abstract void Run(); }
                public static string One() => Random.mkStdGen(System.DateTime.Now.Ticks);
                public static string Two() => Random.mkStdGen(System.DateTime.Now.Ticks) + "," + Random.mkStdGen(System.DateTime.Now.Ticks);
                public static string Nested() => Runner.Run();
                public static string Replay() => Random.mkStdGen(5);
                public static string Year() => new System.DateTime(System.DateTime.UnixEpoch.Ticks).Year.ToString();
                static class Runner { public static string Run() => Random.mkStdGen(System.DateTime.Now.Ticks); }
            }
        }
        """;

    public static void CompileCsCheck(string path, bool runtimeCore = false) => StandIns.Compile(path, CsCheck, runtimeCore);
}
