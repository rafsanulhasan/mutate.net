using MutateNet.Core;
using MutateNet.CSharp;
using MutateNet.CSharp.Il;

namespace MutateNet.Mtp.Tests;

/// <summary>
/// Builds tests/fixtures/Generated.Tests and mutates tests/fixtures/Generated with IL mutation of generated code: a custom incremental
/// generator's output and the Regex generator's, next to the hand-written code's source mutants, in one assembly.
/// </summary>
public sealed class GeneratedCodeFixture : IAsyncLifetime
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-mtp-gen-").FullName;

    public MutationBuildResult Build { get; private set; } = null!;

    public SchedulerResult Testing { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string samples = Path.Combine(SampleFixture.FindRepositoryRoot(), "tests", "fixtures");
        string output = Path.Combine(_root, "tests-bin");
        await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(samples, "Generated.Tests", "Generated.Tests.csproj")}\" -c Release -o \"{output}\" -nologo -v q");

        // The load reads the generator from its own output folder, which the build above (with -o) does not fill.
        await SampleFixture.RunAsync("dotnet", $"build \"{Path.Combine(samples, "Generated.Generator", "Generated.Generator.csproj")}\" -nologo -v q");

        var module = new CSharpLanguageModule { IlMutation = IlMutationMode.Generated };
        Build = await module.BuildAsync(
            new MutationBuildRequest(Path.Combine(samples, "Generated", "Generated.csproj"), Path.Combine(_root, "mutated"), MutationFilter.All),
            CancellationToken.None);
        Assert.Empty(Build.Errors);

        await using var runner = new MtpTestRunner(new MtpTestRunnerOptions
        {
            TestApplicationPath = Path.Combine(output, "Generated.Tests.dll"),
            MutatedAssemblyPath = Build.ArtifactPath!,
            MutantCount = Build.Mutants.Count,
            WorkingDirectory = Path.Combine(_root, "work"),
            Concurrency = 2,
        });
        Testing = await MutantScheduler.RunAsync(Build.Mutants, runner, new SchedulerOptions { Concurrency = 2 }, null, CancellationToken.None);
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class GeneratedCodeTests(GeneratedCodeFixture sample) : IClassFixture<GeneratedCodeFixture>
{
    private const string RangeFile = "generated/Generated.Generator/Generated.Generator.RangeGenerator/Percent.Range.cs";

    private Mutant[] MutantsOn(string code)
    {
        string text = sample.Build.SourceTexts[RangeFile];
        int line = text.Split('\n').Select((l, i) => (l, i)).First(l => l.l.Contains(code, StringComparison.Ordinal)).i + 1;
        return [.. sample.Build.Mutants.Where(m => m.FilePath == RangeFile && m.Location.StartLine == line)];
    }

    [Fact]
    public void Generated_code_gets_IL_mutants_next_to_the_source_mutants_of_hand_written_code()
    {
        Mutant half = Assert.Single(sample.Build.Mutants, m => m.FilePath == "Percent.cs");
        Assert.Null(half.Origin);
        Assert.Equal(MutantStatus.Killed, half.Status);

        Mutant[] il = [.. sample.Build.Mutants.Where(m => m.Origin == "il")];
        Assert.Equal(sample.Build.Mutants.Count - 1, il.Length);
        Assert.Contains(il, m => m.FilePath == RangeFile);
        Assert.Contains(il, m => m.FilePath.EndsWith("/RegexGenerator.g.cs", StringComparison.Ordinal));
        Assert.All(il, m => Assert.StartsWith("generated/", m.FilePath, StringComparison.Ordinal));
        Assert.All(il.Select(m => m.FilePath).Distinct(), path => Assert.True(sample.Build.SourceTexts.ContainsKey(path), path));

        // Every mutant was placed in the one assembly and judged: none broke the build or the IL.
        Assert.DoesNotContain(sample.Build.Mutants, m => m.Status is MutantStatus.CompileError or MutantStatus.RuntimeError or MutantStatus.Pending);
    }

    [Fact]
    public void IL_mutants_in_generated_code_are_killed_survive_or_go_uncovered_as_the_tests_decide()
    {
        // Contains is tested at both ends: every mutant of its condition is killed.
        Mutant[] contains = MutantsOn("return value >= Min && value <= Max;");
        Assert.NotEmpty(contains);
        Assert.All(contains, m => Assert.Equal(MutantStatus.Killed, m.Status));

        // Clamp is tested away from its edges: < → <= and > → >= survive.
        Assert.Equal(MutantStatus.Survived, Assert.Single(MutantsOn("if (value < Min)"), m => m.MutatorId == "il.compare.lt-to-le").Status);
        Assert.Equal(MutantStatus.Survived, Assert.Single(MutantsOn("return value > Max ? Max : value;"), m => m.MutatorId == "il.branch.gt-to-ge").Status);

        // Width has no test.
        Assert.All(MutantsOn("return Max - Min + 1;"), m => Assert.Equal(MutantStatus.NoCoverage, m.Status));

        Assert.True(sample.Build.Mutants.Count(m => m.Origin == "il" && m.Status == MutantStatus.Killed) > 10);
    }
}
