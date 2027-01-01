using System.Reflection;
using System.Runtime.Loader;
using FSharp.Compiler.Diagnostics;
using Microsoft.FSharp.Control;
using Microsoft.FSharp.Core;
using MutateNet.Mtp;

namespace MutateNet.FSharp.Tests;

/// <summary>Survivors in files that work with threads get a look with pauses, which the F# switch knows too.</summary>
public sealed class ThreadsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-fsharp-threads-").FullName;

    public void Dispose() => TestSandbox.TryDeleteDirectory(_root);

    [Theory]
    [InlineData("let run a = lock gate (fun () -> a + 1)", true)]
    [InlineData("let run a = Interlocked.Increment(&count) + a", true)]
    [InlineData("[<VolatileField>]\nlet mutable ready = false\nlet run a = a + 1", true)]
    [InlineData("let agent = MailboxProcessor.Start(fun inbox -> async { return () })\nlet run a = a + 1", true)]
    [InlineData("let seen = System.Collections.Concurrent.ConcurrentDictionary<int, int>()\nlet run a = a + 1", true)]
    [InlineData("let clock = 1\nlet unlock a = a + 1", false)]
    [InlineData("let run a = task { return a + 1 }", false)]
    [InlineData("", false)]
    public void A_file_counts_by_the_names_in_it(string source, bool threads) => FSharpLanguageModule.UsesThreads(source).ShouldBe(threads);

    [Theory]
    [InlineData("let run (a: int) = lock (obj ()) (fun () -> a + 1)", true)]
    [InlineData("let run (a: int) = a + 1", false)]
    public void Its_mutants_are_flagged(string code, bool threads)
    {
        string source = $"module Shop\n{code}\n";

        List<Core.Mutant> mutants = FSharpLanguageModule.CreateMutants("Shop.fs", source, FSharpCode.Find(source), 1);

        Assert.Multiple(() => mutants.ShouldNotBeEmpty(), () => mutants.ShouldAllBe(m => m.UsesThreads == threads));
    }

    [Fact]
    public void The_switch_pauses_and_runs_the_original_code_when_told()
    {
        string file = Path.Combine(_root, "Control.fs"), assembly = Path.Combine(_root, "Control.dll");
        using ControlPage page = ControlPage.Create(Path.Combine(_root, "page.ctl"), 3);
        // The path in the source, because the environment belongs to every test of this process.
        const string variable = "Environment.GetEnvironmentVariable \"MUTATE_CONTROL_FILE\"";
        string source = FSharpLanguageModule.ControlSource(3);
        source.ShouldContain(variable);
        File.WriteAllText(file, source.Replace(variable, $"@\"{page.Path}\"", StringComparison.Ordinal));
        Tuple<FSharpDiagnostic[], FSharpOption<Exception>?> compiled = FSharpAsync.RunSynchronously(
            FSharpCode.Checker.Compile(["fsc.exe", .. FSharpCode.Options, "-o:" + assembly, file], null), null, TestContext.Current.CancellationToken);
        compiled.Item1.Where(d => d.Severity.IsError).Select(d => d.ToString()).ShouldBeEmpty();
        var context = new AssemblyLoadContext(null, isCollectible: true);
        try
        {
            Type control = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(assembly))).GetTypes().Single(t => t.Name == "MutantControl");
            MethodInfo isActive = control.GetMethod("Is", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            bool Is(int id) => (bool)isActive.Invoke(null, [id])!;

            page.Activate(2, hitLimit: 10, Pauses.AtMutant);
            Assert.Multiple(() => Is(2).ShouldBeTrue(), () => Is(1).ShouldBeFalse());
            page.Activate(2, hitLimit: 10, Pauses.AtOriginal);
            Assert.Multiple(() => Is(2).ShouldBeFalse(), () => page.ActiveHits.ShouldBe(1));
            // A watch beside the pauses still counts the others down.
            page.StartWatching([10, 1, 1, 1]);
            Is(1).ShouldBeFalse();
            Should.Throw<TargetInvocationException>(() => Is(1));
            page.StopReason.ShouldBe(HitLimitCause.Watch);
            page.Activate(2, hitLimit: 10);
            Is(2).ShouldBeTrue();
        }
        finally
        {
            context.Unload();
        }
    }
}
