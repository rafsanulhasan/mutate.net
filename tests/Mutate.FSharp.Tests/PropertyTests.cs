using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using FsCheck;
using FsCheck.Fluent;
using FSharp.Compiler.Diagnostics;
using Microsoft.FSharp.Control;
using MutateNet.Core;

namespace MutateNet.FSharp.Tests;

/// <summary>Laws of the F# mutators, on generated functions of numbers and conditions in the layouts F# is written in.</summary>
public sealed class PropertyTests
{
    private const string Is = FSharpSchemata.IsFunction;

    private static readonly string[] s_numberOperators = ["+", "-", "*", "/", "%", "&&&", "|||", "^^^", "<<<", ">>>"];
    private static readonly string[] s_comparisons = ["<", "<=", ">", ">=", "=", "<>"];

    private static readonly Config s_config = Config.QuickThrowOnFailure.WithMaxTest(60);

    private static Gen<string> Leaf { get; } = Gen.Elements("a", "b", "c", "0", "1", "2", "7", "-3");

    /// <summary>An operand: as it is, so that precedence decides, or in parentheses.</summary>
    private static Gen<string> Operand(int depth) =>
        from text in Number(depth)
        from parentheses in Gen.Elements(true, false)
        select parentheses ? $"({text})" : text;

    private static Gen<string> Number(int depth) =>
        depth == 0
            ? Leaf
            : Gen.OneOf(
                Leaf,
                from left in Operand(depth - 1)
                from op in Gen.Elements(s_numberOperators)
                from right in Operand(depth - 1)
                select $"{left} {op} {right}",
                from operand in Number(depth - 1)
                from op in Gen.Elements("-", "~~~")
                select $"{op}({operand})",
                from condition in Condition(depth - 1)
                from yes in Number(depth - 1)
                from no in Number(depth - 1)
                select $"(if {condition} then {yes} else {no})");

    /// <summary>One side of a comparison. The bit operators bind no tighter than it does, so they need parentheses.</summary>
    private static Gen<string> Side(int depth) =>
        Gen.OneOf(
            from left in Leaf
            from op in Gen.Elements("+", "-", "*")
            from right in Leaf
            select $"{left} {op} {right}",
            from text in Number(depth)
            select $"({text})");

    private static Gen<string> Condition(int depth) =>
        Gen.OneOf(
            Gen.Elements("true", "false"),
            from left in Side(depth)
            from op in Gen.Elements(s_comparisons)
            from right in Side(depth)
            select $"{left} {op} {right}",
            from operand in depth == 0 ? Gen.Constant("a < b") : Condition(depth - 1)
            select $"not ({operand})",
            from left in depth == 0 ? Gen.Constant("a < b") : Condition(depth - 1)
            from op in Gen.Elements("&&", "||")
            from right in depth == 0 ? Gen.Constant("b < c") : Condition(depth - 1)
            select $"{left} {op} {right}");

    /// <summary>A function body on lines of its own.</summary>
    private static Gen<string> Body { get; } =
        from first in Number(2)
        from second in Number(2)
        from third in Number(1)
        from condition in Condition(1)
        from layout in Gen.Elements(
            "    {0}\n",
            "    let x = {0}\n    x + ({1})\n",
            "    if {3} then\n        {0}\n    else\n        {1}\n",
            "    ({0})\n    + ({1})\n",
            "    match {0} with\n    | 0 -> {1}\n    | n when n > 1 -> {2}\n    | _ -> 5\n",
            "    let mutable sum = 0\n\n    for i in 1 .. 3 do\n        sum <- sum + i\n        sum <- sum * ({2})\n\n    sum\n")
        select string.Format(CultureInfo.InvariantCulture, layout, first, second, third, condition);

    /// <summary>A module of up to <paramref name="most"/> functions <c>f0</c>, <c>f1</c>, ...</summary>
    private static Gen<string> Module(int least, int most) =>
        from count in Gen.Choose(least, most)
        from bodies in Gen.ArrayOf(Body, count)
        select "module Generated\n\n" + string.Join('\n', bodies.Select((body, i) => $"let f{i} (a: int) (b: int) (c: int) : int =\n{body}"));

    private static List<FSharpCandidate> AllMutants(string source, bool typed = false) => FSharpSchemata.Nestable(FSharpCode.Find(source, _ => true, typed));

    private static List<(FSharpCandidate Candidate, int Id)> Numbered(IEnumerable<FSharpCandidate> candidates) => [.. candidates.Select((c, i) => (c, i + 1))];

    private static void Check(Func<string, bool> law) => Prop.ForAll(Module(1, 3).ToArbitrary(), law).Check(s_config);

    [Fact]
    public void Source_with_all_its_mutants_still_parses() =>
        Check(source => !FSharpCode.Parse(FSharpSchemata.Place(source, Numbered(AllMutants(source))).Text).ParseHadErrors);

    [Fact]
    public void One_mutant_changes_only_the_text_it_marks() =>
        Check(source => AllMutants(source).TrueForAll(candidate =>
        {
            (string text, List<PlacedMutant> placed) = FSharpSchemata.Place(source, [(candidate, 1)]);
            PlacedMutant place = Assert.Single(placed);
            string original = source[candidate.Start..candidate.End];
            string site = text[place.SiteStart..place.SiteEnd];
            return text[..place.SiteStart] == source[..candidate.Start]
                && text[place.SiteEnd..] == source[candidate.End..]
                && WithoutSpace(text[place.CodeStart..place.CodeEnd]) == (candidate.Placement == FSharpPlacement.Guard ? WithoutSpace(Is + " 1") : WithoutSpace(candidate.Code))
                && WithoutSpace(site) == WithoutSpace(candidate.Placement == FSharpPlacement.Guard ? $"when not ({Is} 1)" : $"(if {Is} 1 then {candidate.Code} else {original})");
        }));

    private static string WithoutSpace(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Fact]
    public void Every_mutant_has_a_place_and_places_nest_as_their_originals_do() =>
        Check(source =>
        {
            List<(FSharpCandidate Candidate, int Id)> mutants = Numbered(AllMutants(source));
            Dictionary<int, PlacedMutant> placed = FSharpSchemata.Place(source, mutants).Placed.ToDictionary(p => p.Id);
            return placed.Count == mutants.Count && mutants.Zip(mutants.Skip(1)).All(pair =>
            {
                (FSharpCandidate outer, FSharpCandidate next) = (pair.First.Candidate, pair.Second.Candidate);
                (PlacedMutant a, PlacedMutant b) = (placed[pair.First.Id], placed[pair.Second.Id]);
                return (outer.Start, outer.End) == (next.Start, next.End) ? (a.SiteStart, a.SiteEnd) == (b.SiteStart, b.SiteEnd)
                    : next.Start < outer.End ? a.SiteStart < b.SiteStart && b.SiteEnd <= a.SiteEnd
                    : a.SiteEnd <= b.SiteStart;
            });
        });

    [Fact]
    public void Ids_and_keys_are_unique_and_keys_survive_edits_elsewhere() =>
        Check(source =>
        {
            const string added = "module Generated\n\n// Text above moves everything down.\nlet other (z: string) = z.Length\n";
            string edited = source.Replace("module Generated\n", added, StringComparison.Ordinal);
            List<Mutant> before = FSharpLanguageModule.CreateMutants("G.fs", source, AllMutants(source), 10);
            List<Mutant> after = FSharpLanguageModule.CreateMutants("G.fs", edited, AllMutants(edited), 1);
            return before.Select(m => m.Id).SequenceEqual(Enumerable.Range(10, before.Count))
                && before.Select(m => m.Key).Distinct().Count() == before.Count
                && before.Select(m => m.Key).SequenceEqual(after.Select(m => m.Key));
        });

    [Fact]
    public void Locations_mark_the_original_text() =>
        Check(source =>
        {
            string[] lines = source.Split('\n');
            return FSharpLanguageModule.CreateMutants("G.fs", source, AllMutants(source), 1).TrueForAll(m =>
                source.Substring(m.Location.SpanStart, m.Location.SpanLength) == m.OriginalText
                && lines[m.Location.StartLine - 1][(m.Location.StartColumn - 1)..].StartsWith(m.OriginalText.Split('\n')[0], StringComparison.Ordinal)
                && lines[m.Location.EndLine - 1][..(m.Location.EndColumn - 1)].EndsWith(m.OriginalText.Split('\n')[^1], StringComparison.Ordinal));
        });

    /// <summary>
    /// The law that mutation testing stands on: with no mutant active the program is the original one, and with one
    /// active it is the program one gets by making that change in the source by hand.
    /// </summary>
    [Fact]
    public void Switching_a_mutant_on_is_the_same_as_editing_the_source() =>
        Prop.ForAll(Module(6, 6).ToArbitrary(), source =>
        {
            List<(FSharpCandidate Candidate, int Id)> mutants = Numbered(AllMutants(source, typed: true));
            // A change over several lines cannot be made by a plain replacement: the lines would lose their layout.
            (FSharpCandidate Candidate, int Id)[] edits = [.. mutants.Where(m => !m.Candidate.Code.Contains('\n', StringComparison.Ordinal))];
            var edited = new StringBuilder("module Edited\n");
            foreach ((FSharpCandidate candidate, int id) in edits)
            {
                (int start, int end) = FunctionAt(source, candidate.Start);
                string change = candidate.Placement == FSharpPlacement.Guard ? " when false" : $"({(candidate.Shown is null ? candidate.Replacement : candidate.Code)})";
                string function = string.Concat(source.AsSpan(start, candidate.Start - start), change, source.AsSpan(candidate.End, end - candidate.End));
                edited.Append(CultureInfo.InvariantCulture, $"module M{id} =\n").Append(Indented(function)).Append('\n');
            }

            const string control = "namespace MutateNet.Runtime\n\nmodule MutantControl =\n    let mutable Active = 0\n    let Is (id: int) = (id = Active)\n";
            Assembly program = Compile(
                ("Control.fs", control),
                ("Original.fs", source),
                ("Mutated.fs", FSharpSchemata.Place(source, mutants).Text.Replace("module Generated", "module Mutated", StringComparison.Ordinal)),
                ("Edited.fs", edited.ToString()));
            PropertyInfo active = program.GetType("MutateNet.Runtime.MutantControl")!.GetProperty("Active")!;
            string Run(string type, string function) => Results(program.GetType(type)!.GetMethod(function)!);

            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(Run("Generated", $"f{i}"), Run("Mutated", $"f{i}"));
            }

            foreach ((FSharpCandidate candidate, int id) in edits)
            {
                string function = source[(FunctionAt(source, candidate.Start).Start + "let ".Length)..].Split(' ')[0];
                active.SetValue(null, id);
                Assert.True(Run($"Edited+M{id}", function) == Run("Mutated", function), $"{candidate.MutatorId}: {source[candidate.Start..candidate.End]} -> {candidate.Replacement} in{Environment.NewLine}{source}");
            }
        }).Check(s_config.WithMaxTest(1));

    private static (int Start, int End) FunctionAt(string source, int offset)
    {
        int start = source.LastIndexOf("\nlet f", offset, StringComparison.Ordinal) + 1;
        int next = source.IndexOf("\nlet f", offset, StringComparison.Ordinal);
        return (start, next < 0 ? source.Length : next);
    }

    private static string Indented(string text) => string.Join('\n', text.TrimEnd('\n').Split('\n').Select(line => line.Length == 0 ? line : "    " + line));

    /// <summary>What a function gives for a few arguments: its value, or the exception it throws.</summary>
    private static string Results(MethodInfo function)
    {
        var results = new StringBuilder();
        foreach (int a in (int[])[-2, 0, 1, 5])
        {
            foreach (int b in (int[])[-1, 0, 3])
            {
                foreach (int c in (int[])[0, 2])
                {
                    try
                    {
                        results.Append(function.Invoke(null, [a, b, c]));
                    }
                    catch (TargetInvocationException ex)
                    {
                        results.Append(ex.InnerException!.GetType().Name);
                    }

                    results.Append(' ');
                }
            }
        }

        return results.ToString();
    }

    private static Assembly Compile(params (string Name, string Text)[] sources)
    {
        string folder = Directory.CreateTempSubdirectory("mutate-fsharp-").FullName;
        try
        {
            foreach ((string name, string text) in sources)
            {
                File.WriteAllText(Path.Combine(folder, name), text);
            }

            string output = Path.Combine(folder, "Program.dll");
            (FSharpDiagnostic[] diagnostics, _) = FSharpAsync.RunSynchronously(
                FSharpCode.Checker.Compile(["fsc.exe", .. FSharpCode.Options, "--optimize-", "--out:" + output, .. sources.Select(s => Path.Combine(folder, s.Name))], null),
                null,
                TestContext.Current.CancellationToken);
            Assert.Empty(diagnostics.Where(d => d.Severity.IsError).Select(d => d.ToString()));
            return new AssemblyLoadContext("generated", isCollectible: true).LoadFromStream(new MemoryStream(File.ReadAllBytes(output)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
