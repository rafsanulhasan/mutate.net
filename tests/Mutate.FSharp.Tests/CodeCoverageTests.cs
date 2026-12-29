using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using FSharp.Compiler.Diagnostics;
using Microsoft.FSharp.Control;
using Microsoft.FSharp.Core;
using MutateNet.Core;
using MutateNet.Mtp;

namespace MutateNet.FSharp.Tests;

/// <summary>What the coverage probes count in compiled F# code.</summary>
public sealed class CodeCoverageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-fsharp-coverage-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Fact]
    public void An_if_that_was_only_true_and_a_lambda_that_never_ran_are_told_and_a_loop_needs_no_empty_range()
    {
        ReportFileCoverage file = Measure(
            """
            module Shop
            let discount total =
                let mutable off = 0
                if total > 10 then
                    off <- 1
                off
            let both total =
                let mutable off = 0
                if total > 10 then
                    off <- 1
                off
            let names (all: int list) = all |> List.map (fun n -> n + 1) |> List.length
            let sum n =
                let mutable all = 0
                for i in 1 .. n do
                    all <- all + i
                all
            let run () = discount 50 + both 50 + both 5 + names [] + sum 3
            """);

        Assert.Multiple(
            () => file.UncoveredLines.ShouldBeEmpty(),
            () => file.PartlyCoveredLines.ShouldBe(["4", "12"]),
            () => file.Branches.ShouldBe(new CoverageFigure(7, 8)),
            () => file.Methods.ShouldBe(new CoverageFigure(5, 6)));
    }

    /// <summary>Compiles the module Shop, runs <c>run ()</c> in the copy with probes and reads what they counted.</summary>
    private unsafe ReportFileCoverage Measure(string source)
    {
        string file = Path.Combine(_root, "Shop.fs"), assembly = Path.Combine(_root, "Shop.dll"), probed = Path.Combine(_root, "probed");
        File.WriteAllText(file, source);
        Tuple<FSharpDiagnostic[], FSharpOption<Exception>?> compiled = FSharpAsync.RunSynchronously(
            FSharpCode.Checker.Compile(["fsc.exe", .. FSharpCode.Options, "--debug:portable", "--optimize-", "-o:" + assembly, file], null), null, TestContext.Current.CancellationToken);
        compiled.Item1.Where(d => d.Severity.IsError).Select(d => d.ToString()).ShouldBeEmpty();

        var instrumenter = new CoverageInstrumenter();
        Should.NotThrow(() => instrumenter.Instrument(assembly, Path.Combine(_root, "Shop.fsproj"), probed)).ShouldBeNull();
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            Assembly shop = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(Path.Combine(probed, "Shop.dll"))));
            Type probes = shop.GetType("MutateNet.Runtime.CodeCoverageProbes", throwOnError: true)!;
            RuntimeHelpers.RunClassConstructor(probes.TypeHandle);
            nint page = (nint)Pointer.Unbox(probes.GetField("Page", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!);
            // Without a control file the probes count into memory of their own, which holds whatever was there.
            int[] counts = new int[instrumenter.Count + 1];
            Marshal.Copy(counts, 0, page + ControlPage.HeaderSize, counts.Length);
            shop.GetType("Shop", throwOnError: true)!.GetMethod("run")!.Invoke(null, null);
            Marshal.Copy(page + ControlPage.HeaderSize, counts, 0, counts.Length);
            return instrumenter.Read(counts).Values.Single().ToReport().Files!.ShouldHaveSingleItem();
        }
        finally
        {
            context.Unload();
        }
    }
}
