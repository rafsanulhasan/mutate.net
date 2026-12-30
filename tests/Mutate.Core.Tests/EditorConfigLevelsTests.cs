namespace MutateNet.Core.Tests;

/// <summary>The levels of mutators in .editorconfig.</summary>
public sealed class EditorConfigLevelsTests
{
    private static readonly string s_root = Path.GetFullPath("/repo");

    private static EditorConfigLevels Of(string text, params (string Folder, string Text)[] more)
    {
        Dictionary<string, string> files = more.Append((Folder: "", Text: text)).ToDictionary(f => Path.Combine(s_root, f.Folder, ".editorconfig"), f => f.Text);
        return new(path => files.GetValueOrDefault(path));
    }

    private static MutatorLevel? Level(EditorConfigLevels levels, string file, string mutator) => levels.Find(Path.Combine(s_root, file), mutator)?.Level;

    [Fact]
    public void A_mutator_beats_its_group_and_a_group_the_default_wherever_they_stand()
    {
        EditorConfigLevels levels = Of("""
            [*]
            mutate_mutator.rx.throttle.severity = error
            mutate_mutator.rx.severity = none
            mutate_mutator.default.severity = suggestion
            """);

        Assert.Multiple(
            () => Level(levels, "a.cs", "rx.throttle").ShouldBe(MutatorLevel.Error),
            () => Level(levels, "a.cs", "rx.select.remove").ShouldBe(MutatorLevel.None),
            () => Level(levels, "a.cs", "arith.plus-to-minus").ShouldBe(MutatorLevel.Suggestion),
            () => Level(Of(""), "a.cs", "arith.plus-to-minus").ShouldBeNull());
    }

    [Theory]
    [InlineData("error", MutatorLevel.Error)]
    [InlineData("Warning", MutatorLevel.Warning)]
    [InlineData("suggestion", MutatorLevel.Suggestion)]
    [InlineData("silent", MutatorLevel.Silent)]
    [InlineData("none ; why", MutatorLevel.None)]
    [InlineData("none # why", MutatorLevel.None)]
    public void Every_level_is_read(string value, MutatorLevel level) =>
        Level(Of($"[*]\n  mutate_mutator.arith.severity = {value}\r\n"), "a.cs", "arith.plus-to-minus").ShouldBe(level);

    [Theory]
    [InlineData("*", "a.cs", true)]
    [InlineData("*.cs", "src/a.cs", true)]
    [InlineData("*.cs", "src/a.csx", false)]
    [InlineData("*.{cs,fs}", "src/a.fs", true)]
    [InlineData("*.{cs}", "src/a.cs", false)]
    [InlineData("src/*.cs", "src/a.cs", true)]
    [InlineData("src/*.cs", "src/b/a.cs", false)]
    [InlineData("src/**.cs", "src/b/a.cs", true)]
    [InlineData("src/**/a.cs", "src/a.cs", true)]
    [InlineData("/a.cs", "src/a.cs", false)]
    [InlineData("a?.cs", "ab.cs", true)]
    [InlineData("[ab].cs", "b.cs", true)]
    [InlineData("[!ab].cs", "b.cs", false)]
    [InlineData("a{1..3}.cs", "a2.cs", true)]
    [InlineData("a{1..3}.cs", "a4.cs", false)]
    [InlineData("a\\*.cs", "ab.cs", false)]
    [InlineData("[", "a.cs", false)]
    [InlineData("{a,b}/**", "b/c/d.cs", true)]
    public void A_section_is_about_the_files_its_glob_matches(string glob, string file, bool matches) =>
        (Level(Of($"[{glob}]\nmutate_mutator.default.severity = none"), file, "arith.plus-to-minus") is not null).ShouldBe(matches);

    [Fact]
    public void A_closer_file_and_a_later_line_win_up_to_the_root()
    {
        const string outer = "[*]\nmutate_mutator.arith.severity = none\nmutate_mutator.arith.severity = error\nmutate_mutator.rel.severity = silent";
        EditorConfigLevels levels = Of(outer, ("src", "[*]\nmutate_mutator.arith.severity = suggestion\nmutate_mutator.rel.severity = unset"), ("own", "root = true\n[*.cs]\nmutate_mutator.bool.severity = none"));

        Assert.Multiple(
            () => Level(levels, "a.cs", "arith.plus-to-minus").ShouldBe(MutatorLevel.Error),
            () => Level(levels, "src/a.cs", "arith.plus-to-minus").ShouldBe(MutatorLevel.Suggestion),
            () => Level(levels, "src/a.cs", "rel.lt-to-le").ShouldBeNull(),
            () => Level(levels, "own/a.cs", "arith.plus-to-minus").ShouldBeNull(),
            () => levels.Find(Path.Combine(s_root, "own/a.cs"), "bool.not")!.Line.ShouldBe(3),
            () => levels.Names.Select(n => n.Name).ShouldBe(["arith", "arith", "rel", "bool", "arith"], ignoreOrder: true));
    }

    [Theory]
    [InlineData("[*]\nmutate_mutator.arith.*.severity = none", 2, "A group is written without .*")]
    [InlineData("[*]\nmutate_mutator.arith = none", 2, "is no setting")]
    [InlineData("[*]\nmutate_mutator.arith.severity = off", 2, "'off' is no level")]
    [InlineData("[*]\nmutate_mutator.arith.severity = 1", 2, "'1' is no level")]
    [InlineData("mutate_mutator.arith.severity = none", 1, "in front of the first section")]
    public void What_is_wrong_is_told_with_its_line(string text, int line, string message)
    {
        EditorConfigLevels levels = Of(text);
        Level(levels, "a.cs", "arith.plus-to-minus").ShouldBeNull();

        ExclusionProblem problem = levels.Problems.ShouldHaveSingleItem();
        Assert.Multiple(() => problem.Line.ShouldBe(line), () => problem.Message.ShouldContain(message), () => problem.IsError.ShouldBeTrue());
    }

    [Fact]
    public void Files_are_read_from_disk()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, ".editorconfig"), "root = true\n[*]\nmutate_mutator.default.severity = silent");
            new EditorConfigLevels().Find(Path.Combine(folder, "a", "b.py"), "arith.plus-to-minus")!.Level.ShouldBe(MutatorLevel.Silent);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
