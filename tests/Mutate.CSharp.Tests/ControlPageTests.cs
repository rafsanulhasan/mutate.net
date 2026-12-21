using System.Reflection;
using MutateNet.Core;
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

                public static int Power(int value, int exponent)
                {
                    int result = 1;
                    for (int i = 0; i < exponent; i++)
                    {
                        result *= value;
                    }

                    return result;
                }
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
    public void The_runner_reads_how_often_a_call_reaches_each_mutant()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        using ControlPage page = ControlPage.Create(Path.Combine(_directory, "host-1.ctl"), result.Mutants.Count);
        Assert.True(assembly.AttachControlFile(page.Path));
        MethodInfo power = assembly.Assembly.GetType("Sample.Calc")!.GetMethod("Power")!;

        page.StartCoverage();
        Assert.Equal(1024, power.Invoke(null, [2, 10]));
        int[] hits = page.StopCoverage();
        int[] counts = page.ReadHitCounts();

        // The loop condition is evaluated 11 times, the increment and the body 10 times each.
        Mutant condition = result.Mutants.First(m => m.OriginalText == "i < exponent");
        Mutant increment = result.Mutants.First(m => m.OriginalText == "i++");
        Assert.Contains(condition.Id, hits);
        Assert.Equal(11, counts[condition.Id]);
        Assert.Equal(10, counts[increment.Id]);
    }

    [Fact]
    public void An_active_mutant_past_its_hit_limit_throws_and_flags_the_page()
    {
        CSharpMutationResult result = TestCompiler.Mutate(Calculator);
        using MutatedAssembly assembly = TestCompiler.Load(result);
        using ControlPage page = ControlPage.Create(Path.Combine(_directory, "host-1.ctl"), result.Mutants.Count);
        Assert.True(assembly.AttachControlFile(page.Path));
        MethodInfo power = assembly.Assembly.GetType("Sample.Calc")!.GetMethod("Power")!;
        int endless = result.Mutants.First(m => m.OriginalText == "i < exponent" && m.ReplacementText == "true").Id;

        page.Activate(endless, hitLimit: 500);
        var thrown = Assert.Throws<TargetInvocationException>(() => power.Invoke(null, [2, 10]));

        Assert.Equal("HitLimitException", thrown.InnerException!.GetType().Name);
        Assert.True(page.HitLimitReached);
        Assert.Equal(500, page.ActiveHits);

        // The next mutant starts with a fresh count and no flag; without a limit nothing is counted against it.
        int other = result.Mutants.First(m => m.OriginalText == "i < exponent" && m.ReplacementText != "true").Id;
        page.Activate(other, hitLimit: 0);
        power.Invoke(null, [2, 10]);
        Assert.False(page.HitLimitReached);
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
