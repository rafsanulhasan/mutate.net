using Mono.Cecil;

namespace MutateNet.Mtp.Tests;

/// <summary>The rewriting of the property-based testing libraries, on small stand-ins for them.</summary>
public sealed class PropertyTestInputsUnitTests : IDisposable
{
    // The first number of SplitMix64 from seeds 0, 1 and -1, without the sign.
    private const long FromZero = 0x6220A8397B1DCDAF;
    private const long FromOne = 0x110A2DEC89025CC1;
    private const long FromMinusOne = 0x64D971771B652C20;
    private const long Step = 0x1FB21C651E98DF25;

    private readonly string _root = Directory.CreateTempSubdirectory("mutate-inputs-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Library(string name) => Path.Combine(_root, name + ".dll");

    private string[] Fix(string name, string source, long seed = 0)
    {
        StandIns.Compile(Library(name), source);
        PropertyTestInputsResult result = PropertyTestInputs.Fix(_root, seed);
        Assert.Equal(1, result.Fixed.Count + result.Unsupported.Count);
        return [.. result.Fixed];
    }

    [Fact]
    public void Nothing_happens_without_the_libraries()
    {
        PropertyTestInputsResult result = PropertyTestInputs.Fix(_root, 0);

        Assert.Empty(result.Fixed);
        Assert.Empty(result.Unsupported);
    }

    [Theory]
    [InlineData(0, FromZero)]
    [InlineData(1, FromOne)]
    [InlineData(-1, FromMinusOne)]
    public void CsCheck_samples_from_the_seed_on_one_thread(long seed, long first)
    {
        Assert.Equal(["CsCheck"], Fix("CsCheck", PropertyLibraries.CsCheck, seed));

        object[] eight = [8];
        Assert.Equal(
            [
                $"1 1/{first}", $"1 True 1/{first}", $"8 1/{first}", $"8 1/{first}", $"1 1/{first}", $"1 1/{first}", $"1 1/{first}",
                // The threads argument of a worker is its own business.
                $"8 1/{first}", $"8 1/{first}",
                "8 0/1000", "8 0/1001", "8 0/1002", "8 0/1003",
            ],
            StandIns.Call(Library("CsCheck"), "CsCheck.Check",
                ("Sample", eight), ("SampleTwice", eight), ("SampleLong", [8L]), ("SampleSize", eight), ("SampleLambda", eight), ("Single", eight), ("FasterOne", eight),
                ("InWorker", eight), ("InDeepWorker", eight),
                ("SampleParallelOne", eight), ("SampleConcurrentOne", eight), ("Hash", eight), ("InOther", eight)));
    }

    [Fact]
    public void Each_FsCheck_3_test_takes_the_same_sequence_of_seeds()
    {
        Assert.Equal(["FsCheck"], Fix("FsCheck", PropertyLibraries.FsCheck3));

        string[] expected = [Number(0), Number(1), "5", Number(2), "18"];
        for (int test = 0; test < 2; test++)
        {
            Assert.Equal(expected, StandIns.Call(Library("FsCheck"), "FsCheck.Random", ("Next", []), ("Next", []), ("Given", []), ("Next", []), ("Clock", [])));
        }
    }

    [Fact]
    public void FsCheck_2_takes_its_seeds_from_the_sequence_wherever_it_asks_the_clock()
    {
        Assert.Equal(["FsCheck"], Fix("FsCheck", PropertyLibraries.FsCheck2));

        Assert.Equal([Number(0), $"{Number(1)},{Number(2)}", Number(3), "5", "1970"],
            StandIns.Call(Library("FsCheck"), "FsCheck.Check", ("One", []), ("Two", []), ("Nested", []), ("Replay", []), ("Year", [])));
        Assert.Equal([Number(0)], StandIns.Call(Library("FsCheck"), "FsCheck.Random", ("newSeed", [])));
    }

    private static string Number(long n) => (((n * Step) + FromZero) & long.MaxValue).ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("CsCheck", "namespace CsCheck { public class PCG { public PCG(uint a, ulong b) { } public static PCG ThreadPCG => null; } }")]
    [InlineData("CsCheck", "namespace CsCheck { public class Check { public static void Sample() { } } }")]
    [InlineData("CsCheck", "namespace CsCheck { public class PCG { public PCG(uint a, long b) { } public static PCG ThreadPCG => null; } public class Check { public static object Sample() => PCG.ThreadPCG; } }")]
    [InlineData("CsCheck", "namespace CsCheck { public class PCG { public PCG(uint a, ulong b) { } public static PCG ThreadPCG => null; } public class Check { public static object Other() => PCG.ThreadPCG; public static void Sample() { } } }")]
    [InlineData("CsCheck", "namespace CsCheck { public class Fake { public static Fake ThreadPCG => null; } public class PCG { public PCG(uint a, ulong b) { } public static PCG Other => null; } public class Check { public static object Sample() => Fake.ThreadPCG ?? (object)PCG.Other; } }")]
    [InlineData("FsCheck", "namespace FsCheck { public class Other { } }")]
    [InlineData("FsCheck", "namespace FsCheck { public class Rnd { public Rnd(ulong s) { } } public class Random { public static Rnd Create(int x) => null; } }")]
    [InlineData("FsCheck", "namespace FsCheck { public class Rnd { public Rnd(long s) { } } public class Random { public static Rnd Create() => null; } }")]
    [InlineData("FsCheck", "namespace FsCheck { public class Random { public static int mkStdGen(long s) => 0; public static int Replay() => mkStdGen(5); } }")]
    [InlineData("FsCheck", "namespace FsCheck { public class Random { public static int mkStdGen(object s) => 0; public static int mkStdGen(int s) => 0; public static int New() => mkStdGen((int)System.DateTime.Now.Ticks); } }")]
    public void Other_code_is_left_alone(string name, string source)
    {
        StandIns.Compile(Library(name), source);
        byte[] before = File.ReadAllBytes(Library(name));

        PropertyTestInputsResult result = PropertyTestInputs.Fix(_root, 0);

        Assert.Empty(result.Fixed);
        Assert.Equal([name], result.Unsupported);
        Assert.Equal(before, File.ReadAllBytes(Library(name)));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_new_file_takes_the_place_of_the_link_and_is_not_signed(bool runtimeCore)
    {
        string original = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "original")).FullName, "CsCheck.dll");
        PropertyLibraries.CompileCsCheck(original, runtimeCore);
        byte[] before = File.ReadAllBytes(original);
        Assert.True(TestSandbox.TryCreateHardLink(Library("CsCheck"), original, OperatingSystem.IsWindows()));

        Assert.Equal(["CsCheck"], PropertyTestInputs.Fix(_root, 0).Fixed);

        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Equal([Library("CsCheck")], Directory.GetFiles(_root));
        using ModuleDefinition module = ModuleDefinition.ReadModule(Library("CsCheck"));
        Assert.Equal(ModuleAttributes.ILOnly, module.Attributes);
        AssemblyNameReference core = Assert.Single(module.AssemblyReferences, r => r.Name == "System.Private.CoreLib");
        Assert.Equal(runtimeCore ? Environment.Version.Major : 4, core.Version.Major);
        Assert.Equal([0x7c, 0xec, 0x85, 0xd7, 0xbe, 0xa7, 0x79, 0x8e], core.PublicKeyToken);
        TypeDefinition helper = module.GetType("MutateNet.Runtime.FixedInputs");
        Assert.True(helper is { IsNotPublic: true, IsAbstract: true, IsSealed: true, IsClass: true });
        FieldDefinition state = Assert.Single(helper.Fields);
        Assert.True(state is { Name: "s_state", IsPrivate: true, IsStatic: true, IsInitOnly: true });
        MethodDefinition initialize = helper.Methods.Single(m => m.Name == ".cctor");
        Assert.True(initialize is { IsPrivate: true, IsStatic: true, IsHideBySig: true, IsSpecialName: true, IsRuntimeSpecialName: true });
        MethodDefinition current = helper.Methods.Single(m => m.Name == "get_Current");
        Assert.True(current is { IsPublic: true, IsStatic: true, Body.InitLocals: true });
    }

    [Fact]
    public void The_method_added_to_FsCheck_is_public_and_static()
    {
        Fix("FsCheck", PropertyLibraries.FsCheck3);

        using ModuleDefinition module = ModuleDefinition.ReadModule(Library("FsCheck"));
        MethodDefinition next = module.GetType("MutateNet.Runtime.FixedInputs").Methods.Single(m => m.Name != ".cctor");
        Assert.True(next is { Name: "Next", IsPublic: true, IsStatic: true, Body.InitLocals: true });
    }

    [Fact]
    public void A_library_finds_what_it_refers_to_beside_it()
    {
        // Writing the default value of a parameter takes the assembly that declares its type.
        string directory = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        string shared = Path.Combine(directory, "Shared.dll");
        StandIns.Compile(shared, "namespace Shared { public enum Kind : byte { None, Some } }", runtimeCore: true);
        string source = PropertyLibraries.CsCheck.Replace("public static class Check", "public static class Other { public static void Of(Shared.Kind kind = Shared.Kind.Some) { } } public static class Check", StringComparison.Ordinal);
        string library = Path.Combine(directory, "CsCheck.dll");
        StandIns.Compile(library, source, runtimeCore: true, references: shared);
        byte[] original = File.ReadAllBytes(library);

        Assert.Equal(["CsCheck"], PropertyTestInputs.Fix(directory, 0).Fixed);

        File.WriteAllBytes(library, original);
        File.Delete(shared);
        Assert.Equal(["CsCheck"], PropertyTestInputs.Fix(directory, 0).Unsupported);
        Assert.Equal(original, File.ReadAllBytes(library));
    }
}
