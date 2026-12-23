using MutateNet.Cli;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>The equivalent-mutant filters: what they drop, what they must keep, and that what they drop really is equivalent.</summary>
public sealed class EquivalentMutantTests
{
    private static string Source(string body, string returnType, string parameters) => $$"""
        using System;
        using System.Linq;
        using System.Collections.Generic;
        public record struct Money(int Cents)
        {
            public static Money operator *(Money m, int k) => m;
            public static Money operator /(Money m, int k) => m;
        }
        public static class C
        {
            public static {{returnType}} M({{parameters}}) { {{body}} }
        }
        """;

    private static CSharpMutationResult Mutate(string body, string returnType = "int", string parameters = "int a, int b", MutationFilter? filter = null) =>
        TestCompiler.Mutate(Source(body, returnType, parameters), filter);

    private static (string Mutator, string Filter)[] Filtered(string body, string returnType = "int", string parameters = "int a, int b") =>
        [.. Mutate(body, returnType, parameters).EquivalentMutants.Select(e => (e.MutatorId, e.FilterId))];

    [Theory]
    [InlineData("return a * 1;", "int", "int a, int b", "arith.mul-to-div", "equivalent.arithmetic-identity")]
    [InlineData("return a / 1;", "int", "int a, int b", "arith.div-to-mul", "equivalent.arithmetic-identity")]
    [InlineData("return d * 1.0;", "double", "double d", "arith.mul-to-div", "equivalent.arithmetic-identity")]
    [InlineData("return f / 1;", "float", "float f", "arith.div-to-mul", "equivalent.arithmetic-identity")]
    [InlineData("return a + 0;", "int", "int a, int b", "arith.plus-to-minus", "equivalent.arithmetic-identity")]
    [InlineData("return l - 0;", "long", "long l", "arith.minus-to-plus", "equivalent.arithmetic-identity")]
    [InlineData("return a >> 32;", "int", "int a, int b", "bit.shr-to-shl", "equivalent.shift-by-zero")]
    [InlineData("return l << 0;", "long", "long l", "bit.shl-to-shr", "equivalent.shift-by-zero")]
    [InlineData("return x < 300;", "bool", "byte x", "rel.lt-to-le", "equivalent.unreachable-boundary")]
    [InlineData("return -1 >= u;", "bool", "uint u", "rel.ge-to-gt", "equivalent.unreachable-boundary")]
    [InlineData("return c > 70000;", "bool", "char c", "rel.gt-to-ge", "equivalent.unreachable-boundary")]
    [InlineData("return -0;", "int", "int a, int b", "unary.remove-negate", "equivalent.constant-value")]
    [InlineData("return 1 < 2;", "bool", "int a, int b", "rel.lt-to-le", "equivalent.constant-value")]
    [InlineData("return s ?? null;", "string?", "string? s", "null.coalesce-left", "equivalent.coalesce-null")]
    [InlineData("return \"12-3\".ToUpper();", "string", "int a", "string.toupper-to-tolower", "equivalent.case-swap-no-letters")]
    [InlineData("return \"  \".Trim();", "string", "int a", "string.trim-to-empty", "equivalent.trim-constant")]
    [InlineData("return \"x\".TrimStart();", "string", "int a", "string.trimstart-to-trimend", "equivalent.trim-constant")]
    [InlineData("return new[] { a }.First();", "int", "int a, int b", "linq.first-to-last", "equivalent.single-element-linq")]
    [InlineData("return new int[] { a }.Max(x => x * b);", "int", "int a, int b", "linq.max-to-min", "equivalent.single-element-linq")]
    [InlineData("return xs.OrderBy(x => x).Count();", "int", "List<int> xs", "linq.orderby-to-orderbydescending", "equivalent.order-then-count")]
    [InlineData("return xs.OrderByDescending(x => x.Length).Any();", "bool", "string[] xs", "linq.orderbydescending-to-orderby", "equivalent.order-then-count")]
    [InlineData("return Math.Floor((double)a);", "double", "int a, int b", "math.floor-to-ceiling", "equivalent.round-integer")]
    [InlineData("return Math.Ceiling((decimal)(a / b));", "decimal", "int a, int b", "math.ceiling-to-floor", "equivalent.round-integer")]
    public void Equivalent_mutants_are_dropped(string body, string returnType, string parameters, string mutator, string filter)
    {
        CSharpMutationResult result = Mutate(body, returnType, parameters);

        Assert.Contains((mutator, filter), result.EquivalentMutants.Select(e => (e.MutatorId, e.FilterId)));
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId == mutator);
    }

    [Theory]
    [InlineData("return 1 * a;", "int", "int a, int b")] // 1 / a is a real change
    [InlineData("return d + 0;", "double", "double d")] // -0.0 + 0 is +0.0, -0.0 - 0 is -0.0
    [InlineData("return m * 1;", "decimal", "decimal m")] // 1.50m / 1 is 1.5m
    [InlineData("return a * -1;", "int", "int a, int b")] // int.MinValue / -1 throws
    [InlineData("return a % 1;", "int", "int a, int b")]
    [InlineData("return a * 0;", "int", "int a, int b")]
    [InlineData("return d * 1.0000000000000002;", "double", "double d")]
    [InlineData("return x < 255;", "bool", "byte x")]
    [InlineData("return a < 300;", "bool", "int a, int b")]
    [InlineData("return a >> 31;", "int", "int a, int b")]
    [InlineData("return -0.0;", "double", "int a")] // -0.0 and 0.0 are different doubles
    [InlineData("return -a;", "int", "int a, int b")]
    [InlineData("return !!f;", "bool", "bool f")]
    [InlineData("return \"abc\".ToUpper();", "string", "int a")]
    [InlineData("return \"\u24B6\".ToUpper();", "string", "int a")] // a circled letter is no letter to IsLetter, but has a lower case
    [InlineData("return \" x\".TrimStart();", "string", "int a")]
    [InlineData("return \"x\".Trim();", "string", "int a")]
    [InlineData("return new[] { a, b }.First();", "int", "int a, int b")]
    [InlineData("return xs.OrderBy(x => x).First();", "int", "List<int> xs")]
    [InlineData("return xs.OrderBy(x => x).Count(x => x > 0);", "int", "List<int> xs")] // the predicate's calls change order
    [InlineData("return xs.OrderBy(x => x, Comparer<int>.Default).Count();", "int", "List<int> xs")]
    [InlineData("return xs.OrderBy(x => x).Count();", "int", "List<object> xs")]
    [InlineData("return xs.OrderBy(x => x).Sum();", "int", "List<int> xs")] // checked sums overflow by order
    [InlineData("return Math.Floor(d);", "double", "double d")]
    [InlineData("return Math.Floor((double)f);", "double", "float f")]
    public void Mutants_that_can_be_killed_are_kept(string body, string returnType, string parameters) =>
        Assert.Empty(Filtered(body, returnType, parameters));

    [Theory]
    [InlineData("if (a > 0) { b++; return; } else { b--; }", "statement.remove-return")]
    [InlineData("foreach (int x in new[] { a, b }) { if (x > 0) { b++; continue; } }", "statement.remove-continue")]
    [InlineData("do { if (a > b) continue; else if (a < b) { continue; } } while (++a < 3);", "statement.remove-continue")]
    public void Jumps_to_where_control_goes_anyway_are_dropped(string body, string mutator)
    {
        CSharpMutationResult result = Mutate(body, "void");

        Assert.Contains((mutator, "equivalent.redundant-jump"), result.EquivalentMutants.Select(e => (e.MutatorId, e.FilterId)));
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId == mutator);
    }

    [Theory]
    [InlineData("if (a > 0) { return; } b++;")]
    [InlineData("for (; a < 3; a++) { if (a > b) { continue; } b++; }")]
    [InlineData("while (a < 3) { try { a++; continue; } finally { b++; } }")]
    [InlineData("while (a < 3) { switch (b) { case 1: a++; continue; default: a += 2; break; } b++; }")]
    public void Jumps_that_skip_code_are_kept(string body) =>
        Assert.Empty(Mutate(body, "void").EquivalentMutants);

    [Fact]
    public void User_defined_operators_are_never_assumed_to_be_identities() =>
        Assert.Empty(Filtered("return m * 1;", "Money", "Money m"));

    [Fact]
    public void Keep_equivalent_places_them_all()
    {
        const string Body = "return a * 1 + new[] { b }.Last() + (a << 0);";
        CSharpMutationResult filtered = Mutate(Body);
        CSharpMutationResult kept = Mutate(Body, filter: new MutationFilter { KeepEquivalent = true });

        Assert.Equal(["arith.mul-to-div", "linq.last-to-first", "bit.shl-to-shr", "bit.shl-to-ushr"], filtered.EquivalentMutants.Select(e => e.MutatorId));
        Assert.Empty(kept.EquivalentMutants);
        Assert.Equal(kept.Mutants.Count, filtered.Mutants.Count + filtered.EquivalentMutants.Count);
    }

    [Fact]
    public void One_filter_can_be_turned_off()
    {
        const string Body = "return a * 1 + (a << 0);";
        CSharpMutationResult result = Mutate(Body, filter: new MutationFilter { DisabledEquivalentFilters = ["equivalent.shift-by-zero"] });

        Assert.Equal(["equivalent.arithmetic-identity"], result.EquivalentMutants.Select(e => e.FilterId));
        Assert.Contains(result.Mutants, m => m.MutatorId == "bit.shl-to-shr");
        Assert.Empty(Mutate(Body, filter: new MutationFilter { DisabledEquivalentFilters = ["equivalent.*"] }).EquivalentMutants);
    }

    [Fact]
    public void A_filtered_mutant_records_where_it_was()
    {
        EquivalentMutant mutant = Assert.Single(Mutate("return a * 1;").EquivalentMutants);

        Assert.Equal("src/Sample.cs", mutant.FilePath);
        Assert.Equal(11, mutant.Line);
        Assert.Equal("a * 1", mutant.OriginalText);
        Assert.Equal("a / 1", mutant.ReplacementText);
    }

    [Fact]
    public void Constants_in_field_initializers_and_expression_bodies_are_compared_too()
    {
        CSharpMutationResult result = TestCompiler.Mutate("""
            public static class C
            {
                public static readonly bool Field = 1 < 2;
                public static bool Body() => 3 > 2;
            }
            """);

        Assert.Equal(["rel.lt-to-le", "rel.gt-to-ge"], result.EquivalentMutants.Select(e => e.MutatorId));
    }

    /// <summary>
    /// Every mutant a filter drops, placed anyway and run: it must return what the original returns for every input
    /// (and throw when it throws).
    /// </summary>
    [Fact]
    public void Dropped_mutants_behave_like_the_original()
    {
        const string Source = """
            using System;
            using System.Linq;
            public static class C
            {
                public static long M(int a, int b, byte x, uint u)
                {
                    long r = a * 1 + b / 1 + (a + 0) + (b - 0) + (a << 0) + (a >> 32) + (a >>> 64) + (long)u * 1;
                    if (x < 256) r += 1;
                    if (x >= -1) r += 2;
                    if (u <= -1) r += 4;
                    if (1 < 2) r += 8;
                    r += new[] { a }.First() + new[] { b }.Max(v => v + 1) + new[] { a }.OrderByDescending(v => v).Last();
                    r += new[] { a, b, a }.OrderBy(v => v).Count() + (new[] { b }.OrderBy(v => -v).Any() ? 16 : 0);
                    r += (long)Math.Floor((double)a) + (long)Math.Ceiling((decimal)b) - 0;
                    return r;
                }

                public static int J(int a)
                {
                    int r = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        r += i;
                        if (i == a) { r += 10; continue; }
                        else if (i > a) { r += 1; continue; }
                    }

                    Local();
                    return r;

                    void Local()
                    {
                        if (a > 0) { r *= 2; return; }
                        else { r += 7; }
                    }
                }

                public static string S(string? s) => (s ?? null) + "1-2".ToUpperInvariant() + " ".Trim() + "a".TrimEnd() + (-0).ToString();
            }
            """;
        CSharpMutationResult filtered = TestCompiler.Mutate(Source);
        CSharpMutationResult kept = TestCompiler.Mutate(Source, new MutationFilter { KeepEquivalent = true });
        Assert.True(filtered.EquivalentMutants.Count >= 20, $"only {filtered.EquivalentMutants.Count} filtered");

        HashSet<MutantKey> placed = [.. filtered.Mutants.Select(m => m.Key)];
        Mutant[] equivalent = [.. kept.Mutants.Where(m => !placed.Contains(m.Key))];
        Assert.Equal(filtered.EquivalentMutants.Count, equivalent.Length);

        using MutatedAssembly assembly = TestCompiler.Load(kept);
        int[] ints = [0, 1, -1, 7, -300, int.MaxValue, int.MinValue];
        byte[] bytes = [0, 1, 255];
        uint[] uints = [0, 1, uint.MaxValue];
        foreach (Mutant mutant in equivalent)
        {
            foreach (int a in ints)
            {
                foreach (int b in ints.Where(v => v != 0))
                {
                    foreach ((byte x, uint u) in bytes.Zip(uints))
                    {
                        Assert.Equal(Outcome(() => assembly.Call(0, "C", "M", a, b, x, u)), Outcome(() => assembly.Call(mutant.Id, "C", "M", a, b, x, u)));
                    }
                }
            }

            foreach (int a in ints)
            {
                Assert.Equal(Outcome(() => assembly.Call(0, "C", "J", a)), Outcome(() => assembly.Call(mutant.Id, "C", "J", a)));
            }

            foreach (string? s in new[] { null, "", "x" })
            {
                Assert.Equal(Outcome(() => assembly.Call(0, "C", "S", s)), Outcome(() => assembly.Call(mutant.Id, "C", "S", s)));
            }
        }

        static string Outcome(Func<object?> call)
        {
            try
            {
                return "value " + call();
            }
            catch (System.Reflection.TargetInvocationException ex)
            {
                return "throws " + ex.InnerException!.GetType().Name;
            }
        }
    }

    [Fact]
    public void The_report_counts_and_lists_them()
    {
        CSharpMutationResult mutation = Mutate("return a * 1 + (a << 0);");
        var result = new MutationBuildResult
        {
            ProjectName = "Sample",
            ProjectPath = "Sample.csproj",
            Language = "csharp",
            Mutants = mutation.Mutants,
            EquivalentMutants = mutation.EquivalentMutants,
            Timings = new PhaseTimings(),
        };

        MutationReport report = MutationReport.Create("test", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, [result]);

        Assert.Equal(3, report.EquivalentFiltered);
        Assert.Equal(3, report.Projects[0].EquivalentMutants!.Count);
        Assert.Equal(mutation.Mutants.Count, report.Score.Total + report.Score.NotCounted);
        Assert.Equal(
            "3 equivalent mutants filtered (shift-by-zero 2, arithmetic-identity 1); --keep-equivalent keeps them",
            CliApp.EquivalentLine(mutation.EquivalentMutants));
    }

    [Fact]
    public void The_options_come_from_the_command_line_and_mutate_json()
    {
        CommandLine commandLine = CommandLine.Parse(["run", "--keep-equivalent", "--disable-equivalent-filter", "equivalent.constant-value"]);
        Assert.Empty(commandLine.Errors);

        MutationFilter fromArgs = CliApp.ParseRunOptions(commandLine, new MutateConfig(), Path.GetTempPath(), out _)!.Filter;
        Assert.True(fromArgs.KeepEquivalent);
        Assert.Equal(["equivalent.constant-value"], fromArgs.DisabledEquivalentFilters);

        MutationFilter fromConfig = CliApp.ParseRunOptions(CommandLine.Parse(["run"]), new MutateConfig { KeepEquivalent = true }, Path.GetTempPath(), out _)!.Filter;
        Assert.True(fromConfig.KeepEquivalent);
        Assert.False(CliApp.ParseRunOptions(CommandLine.Parse(["run"]), new MutateConfig(), Path.GetTempPath(), out _)!.Filter.KeepEquivalent);
    }

    [Fact]
    public async Task List_mutators_lists_the_filters()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.Equal(CliApp.Success, await CliApp.RunAsync(["list-mutators"], "dotnet mutate", output, error, TestContext.Current.CancellationToken));
        foreach (Core.MutatorDescriptor filter in MutationEngine.EquivalentFilters)
        {
            Assert.Contains(filter.Id, output.ToString(), StringComparison.Ordinal);
        }
    }
}
