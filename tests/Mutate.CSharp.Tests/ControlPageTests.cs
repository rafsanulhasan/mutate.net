using MutateNet.Mtp;

namespace MutateNet.CSharp.Tests;

/// <summary>The runner and a mutated assembly share one control page: switching mutants and recording hits without a restart.</summary>
public sealed class ControlPageTests : IDisposable
{
    private const string Calculator = """
        namespace Sample
        {
            public static class Calc
            {
                public static int Add(int a, int b) => a + b;

                public static int Sub(int a, int b) => a - b;
            }
        }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("mutate-control-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void The_runner_switches_the_active_mutant_through_the_page()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        using ControlPage page = ControlPage.Create(Path.Combine(_directory, "host-1.ctl"), result.Mutants.Count);
        Assert.True(assembly.AttachControlFile(page.Path));

        Func<object?> add = () => assembly.Assembly.GetType("Sample.Calc")!.GetMethod("Add")!.Invoke(null, [2, 3]);
        Assert.Equal(5, add());

        int addToSub = result.Mutants.Single(m => m.Location.StartLine == 5 && m.ReplacementText.Contains('-', StringComparison.Ordinal)).Id;
        page.ActiveMutant = addToSub;
        Assert.Equal(addToSub, assembly.Active);
        Assert.Equal(-1, add());

        page.ActiveMutant = 0;
        Assert.Equal(5, add());
    }

    [Fact]
    public void The_runner_reads_the_mutants_a_call_reaches()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        using ControlPage page = ControlPage.Create(Path.Combine(_directory, "host-1.ctl"), result.Mutants.Count);
        Assert.True(assembly.AttachControlFile(page.Path));
        Type calc = assembly.Assembly.GetType("Sample.Calc")!;

        page.StartCoverage();
        calc.GetMethod("Sub")!.Invoke(null, [5, 3]);
        int[] subHits = page.StopCoverage();

        page.StartCoverage();
        calc.GetMethod("Add")!.Invoke(null, [5, 3]);
        int[] addHits = page.StopCoverage();

        Assert.Equal([.. result.Mutants.Where(m => m.Location.StartLine == 7).Select(m => m.Id)], subHits);
        Assert.Equal([.. result.Mutants.Where(m => m.Location.StartLine == 5).Select(m => m.Id)], addHits);
    }

    [Fact]
    public void A_page_sized_for_fewer_mutants_is_rejected()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        using ControlPage page = ControlPage.Create(Path.Combine(_directory, "small.ctl"), result.Mutants.Count - 1);

        Assert.False(assembly.AttachControlFile(page.Path));
        Assert.False(assembly.AttachControlFile(Path.Combine(_directory, "missing.ctl")));
    }
}
