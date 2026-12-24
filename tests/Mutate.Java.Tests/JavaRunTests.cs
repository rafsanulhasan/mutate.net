using MutateNet.Core;
using MutateNet.Testing;
using MutateNet.Tree;

namespace MutateNet.Java.Tests;

/// <summary>End to end on tests/fixtures/java-calculator. Skipped without a JDK, Maven or the engine.</summary>
public sealed class JavaRunTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mutate-java-run-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Maven => ToolPath.Find("mvn", null, Environment.GetEnvironmentVariable)!;

    private async Task<(JavaLanguageModule Module, MutationBuildResult Result)> BuildAsync(string project, BytecodeMutationMode bytecode = BytecodeMutationMode.Off, MutationFilter? filter = null)
    {
        Assert.SkipWhen(Maven is null, "Maven was not found.");
        JavaEngine engine;
        try
        {
            engine = JavaEngine.Locate();
        }
        catch (InvalidOperationException ex)
        {
            Assert.Skip(ex.Message);
            throw;
        }

        var module = new JavaLanguageModule(engine) { Bytecode = bytecode };
        MutationBuildResult result = await module.BuildAsync(new MutationBuildRequest(project, Path.Combine(_root, "out"), filter ?? MutationFilter.All), TestContext.Current.CancellationToken);
        return (module, result);
    }

    private JavaTestRunner Runner(JavaLanguageModule module, string? filter = null) => new(new JavaTestRunnerOptions
    {
        Engine = module.Engine,
        Setup = module.Tests!,
        WorkDirectory = Path.Combine(_root, "run"),
        TestFilter = filter is null ? null : TestFilter.Parse(filter),
    });

    [Fact]
    public async Task Verdicts_are_those_of_edits_made_by_hand()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-calculator"), project);
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(project);
        Assert.Empty(result.Errors);
        Assert.Equal(("java", "calculator"), (result.Language, result.ProjectName));
        Assert.Equal(["5 * 2", "a + b"], result.Mutants.Where(m => m.Status == MutantStatus.CompileError).Select(m => m.OriginalText));

        CoverageResult coverage;
        await using (JavaTestRunner runner = Runner(module))
        {
            coverage = await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        // The two cases of a parameterized test are one test.
        Assert.Equal(6, coverage.Tests.Count);
        Assert.All(coverage.Tests, t => Assert.EndsWith("CalculatorTest.java", t.SourceFile, StringComparison.Ordinal));
        Assert.Equal("100, 50", result.Mutants.Single(m => m.RunsOncePerProcess && m.Status == MutantStatus.Survived).OriginalText[9..^1]);
        Assert.Contains(result.Mutants, m => m.Status == MutantStatus.HitLimit);

        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            result.Mutants,
            every: 6,
            copies: 2,
            async copy => Assert.True(await TestAsync(copy)),
            copy => TestAsync(copy, "-o"));
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("java-calculator", 2)]
    [InlineData("java-bytecode", 12)]
    public async Task Verdicts_in_the_compiled_classes_are_those_of_edits_made_by_hand(string fixture, int every)
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture(fixture), project);
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(project, BytecodeMutationMode.All);
        Assert.Empty(result.Errors);
        Assert.All(result.Mutants, m => Assert.Equal("bytecode", m.Origin));
        Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
        Assert.Equal(result.Mutants.Count, result.Mutants.Select(m => m.Key).Distinct().Count());
        await using (JavaTestRunner runner = Runner(module))
        {
            await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        // What annotations generate is in no file that could be edited.
        IReadOnlyList<string> wrong = await HandEdits.CheckAsync(
            project,
            _root,
            [.. result.Mutants.Where(m => m.FilePath.StartsWith("src/", StringComparison.Ordinal) && !m.OriginalText.StartsWith('@'))],
            every,
            copies: 2,
            async copy => Assert.True(await TestAsync(copy)),
            copy => TestAsync(copy, "-o"));
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task Generated_code_and_Kotlin_get_mutants_in_the_compiled_classes()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-bytecode"), project);
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(project, BytecodeMutationMode.Generated);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        await using (JavaTestRunner runner = Runner(module))
        {
            await HandEdits.JudgeAsync(runner, result.Mutants, TestContext.Current.CancellationToken);
        }

        ILookup<string, Mutant> files = result.Mutants.Where(m => m.Origin == "bytecode").ToLookup(m => m.FilePath);
        Assert.Equal(
            ["src/main/java/shop/Item.java", "src/main/kotlin/shop/Prices.kt", "target/generated-sources/annotations/shop/OrderMapperImpl.java"],
            files.Select(f => f.Key).Order(StringComparer.Ordinal));

        // Lombok's code has no text of its own: its mutants are at the annotation. No test can kill one in hashCode.
        Mutant[] lombok = [.. files["src/main/java/shop/Item.java"]];
        Assert.All(lombok, m => Assert.Equal(("@Data", 7, 1), (m.OriginalText, m.Location.StartLine, m.Location.StartColumn)));
        Assert.Contains(lombok, m => m is { Description: "bytecode of <init>: == to !=", Status: MutantStatus.Killed });
        Assert.Contains(lombok, m => m is { Description: "bytecode of equals(): a condition to its opposite", Status: MutantStatus.Killed });
        Assert.DoesNotContain(lombok, m => m.Description.Contains("hashCode", StringComparison.Ordinal) || m.Description.Contains("toString", StringComparison.Ordinal));

        Mutant[] kotlin = [.. files["src/main/kotlin/shop/Prices.kt"]];
        Assert.Equal(
            ["and -> or", "or -> and", "shl -> shr"],
            kotlin.Where(m => m.MutatorId.StartsWith("bytecode.bitwise.", StringComparison.Ordinal)).Select(m => $"{m.OriginalText} -> {m.ReplacementText}"));
        Assert.Equal((MutantStatus.Killed, "record()", ""), kotlin.Where(m => m.MutatorId == "bytecode.call.remove-void").Select(m => (m.Status, m.OriginalText, m.ReplacementText)).Single());
        Assert.Equal(MutantStatus.Killed, files["target/generated-sources/annotations/shop/OrderMapperImpl.java"].First(m => m.MutatorId == "bytecode.compare.eq-to-ne").Status);

        // The source mutants come first and are as before.
        Assert.All(result.Mutants.TakeWhile(m => m.Origin is null), m => Assert.EndsWith(".java", m.FilePath, StringComparison.Ordinal));
        Assert.Equal(Enumerable.Range(1, result.Mutants.Count), result.Mutants.Select(m => m.Id));
    }

    [Fact]
    public async Task Filters_apply_to_the_compiled_classes()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-bytecode"), project);
        (_, MutationBuildResult result) = await BuildAsync(project, BytecodeMutationMode.All, new MutationFilter
        {
            IncludeFiles = ["src/**"],
            ExcludeFiles = ["**/*.java"],
            ExcludeMutators = ["bytecode.arith.*", "bytecode.number.increment"],
        });

        Assert.NotEmpty(result.Mutants);
        Assert.All(result.Mutants, m => Assert.Equal("src/main/kotlin/shop/Prices.kt", m.FilePath));
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId.StartsWith("bytecode.arith.", StringComparison.Ordinal) || m.MutatorId == "bytecode.number.increment");
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(@"a\tb\nc\rd", "a\tb\nc\rd")]
    [InlineData(@"a\\tb", @"a\tb")]
    public void Escapes_of_the_answer_are_undone(string text, string expected) => Assert.Equal(expected, JavaBytecode.Unescape(text));

    private static async Task<bool> TestAsync(string project, params string[] options) =>
        (await ProcessRunner.RunAsync(Maven, ["-q", "-B", .. options, "test"], project, null, HandEdits.Limit * 6, TestContext.Current.CancellationToken)).ExitCode == 0;

    [Fact]
    public async Task A_filter_selects_tests_by_name_and_tag()
    {
        (JavaLanguageModule module, MutationBuildResult result) = await BuildAsync(HandEdits.Fixture("java-calculator"));
        Assert.Empty(result.Errors);
        await using (JavaTestRunner runner = Runner(module, "Category=slow|Name~adds"))
        {
            Assert.Equal(["calculator.CalculatorTest.adds", "calculator.CalculatorTest.addsTheFee"], (await runner.RunCoveragePassAsync(TestContext.Current.CancellationToken)).Tests.Select(t => t.DisplayName).Order());
        }

        await using JavaTestRunner none = Runner(module, "Nothing");
        Assert.Equal(6, (await Assert.ThrowsAsync<NoTestsSelectedException>(() => none.RunCoveragePassAsync(TestContext.Current.CancellationToken))).Discovered);
    }

    [Fact]
    public async Task A_project_that_does_not_build_says_what_Maven_says()
    {
        string project = Path.Combine(_root, "project");
        HandEdits.Copy(HandEdits.Fixture("java-calculator"), project);
        await File.AppendAllTextAsync(Path.Combine(project, "src", "main", "java", "calculator", "Calculator.java"), "broken", TestContext.Current.CancellationToken);

        (_, MutationBuildResult result) = await BuildAsync(project);

        string error = Assert.Single(result.Errors);
        Assert.StartsWith("mvn could not build the project and its tests (exit code 1):", error, StringComparison.Ordinal);
        Assert.Contains("Calculator.java", error, StringComparison.Ordinal);
    }
}
