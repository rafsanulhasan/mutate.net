using System.Globalization;

namespace MutateNet.Core.Tests;

/// <summary>The comments and blocks that switch mutants off and on, in the comments of every language.</summary>
public sealed class SuppressionCommentsTests
{
    /// <summary>Each exclusion as "form first line-last line names -- reason".</summary>
    private static string[] Read(string file, string text)
    {
        (IReadOnlyList<MutantExclusion> exclusions, IReadOnlyList<ExclusionProblem> problems) = SuppressionComments.Read(file, text.ReplaceLineEndings("\n"));
        problems.Select(p => p.ToString()).ShouldBeEmpty();
        return [.. exclusions.Select(e => $"{e.Form} {e.StartLine}-{e.EndLine - 1}{string.Concat(e.Mutators.Select(m => " " + m))}{(e.Reason is null ? "" : " -- " + e.Reason)}")];
    }

    private static string[] Problems(string file, string text) =>
        [.. SuppressionComments.Read(file, text.ReplaceLineEndings("\n")).Problems.Select(p => $"{p.Line.ToString(CultureInfo.InvariantCulture)} {p.Message}")];

    [Theory]
    [InlineData("a.cs", "//")]
    [InlineData("a.razor", "@*", " *@")]
    [InlineData("a.cshtml", "@*", " *@")]
    [InlineData("a.fs", "//")]
    [InlineData("a.fs", "(*", " *)")]
    [InlineData("a.js", "//")]
    [InlineData("a.jsx", "/*", " */")]
    [InlineData("a.mjs", "//")]
    [InlineData("a.ts", "//")]
    [InlineData("a.tsx", "//")]
    [InlineData("a.java", "//")]
    [InlineData("a.kt", "//")]
    [InlineData("a.scala", "/*", " */")]
    [InlineData("a.groovy", "//")]
    [InlineData("a.ipp", "//")]
    [InlineData("a.sx", "#")]
    [InlineData("a.go", "//")]
    [InlineData("a.rs", "//")]
    [InlineData("a.c", "/*", " */")]
    [InlineData("a.cpp", "//")]
    [InlineData("a.hpp", "//")]
    [InlineData("a.php", "//")]
    [InlineData("a.php", "#")]
    [InlineData("a.py", "#")]
    [InlineData("a.s", "//")]
    [InlineData("a.S", "#")]
    [InlineData("a.asm", ";")]
    public void Every_form_is_read_in_the_languages_own_comments(string file, string start, string end = "")
    {
        string open = file == "a.php" ? "<?php " : "";
        string text = $"""
            {open}{start} mutate-disable-next-line{end}
            code
            code {start} mutate-disable-line arith.*, rel.lt-to-le bool.* -- because of it{end}
            {start} #START MUTATE_DISABLE_LINES string.*{end}
            code
            {start} #start mutate_enable_lines{end}
            code
            code
            {start} #END MUTATE_ENABLE_LINES{end}
            code
            {start} #END MUTATE_DISABLE_LINES{end}
            code
            """;

        Read(file, text).ShouldBe(
        [
            "mutate-disable-next-line 2-2",
            "mutate-disable-line 3-3 arith.* rel.lt-to-le bool.* -- because of it",
            "MUTATE_ENABLE_LINES 7-8",
            "MUTATE_DISABLE_LINES 5-10 string.*",
        ]);
    }

    [Theory]
    [InlineData("a.cs", "var a = \"// mutate-disable-line\";")]
    [InlineData("a.cs", "var a = @\"\"\"// mutate-disable-line\";")]
    [InlineData("a.cs", "var a = $\"{b} // mutate-disable-line\";")]
    [InlineData("a.cs", "var a = \"\"\" \" // mutate-disable-line \"\"\";")]
    [InlineData("a.fs", "let a = \"\"\" \" // mutate-disable-line \"\"\"")]
    [InlineData("a.fs", "let a = @\"\\\" + \"// mutate-disable-line\"")]
    [InlineData("a.js", "const a = '// mutate-disable-line';")]
    [InlineData("a.js", "const a = `${b} // mutate-disable-line`;")]
    [InlineData("a.js", "const a = /[/]\\/\\/ mutate-disable-line/;")]
    [InlineData("a.java", "String a = \"\\\" // mutate-disable-line\";")]
    [InlineData("a.kt", "val a = \"\"\"\\ // mutate-disable-line \"\"\"")]
    [InlineData("a.go", "a := `// mutate-disable-line`")]
    [InlineData("a.rs", "let a = r#\"\" // mutate-disable-line\"#;")]
    [InlineData("a.c", "char *a = \"// mutate-disable-line\";")]
    [InlineData("a.cpp", "auto a = R\"x()\" // mutate-disable-line)x\";")]
    [InlineData("a.php", "<?php $a = '# mutate-disable-line';")]
    [InlineData("a.php", "# mutate-disable-line in the page")]
    [InlineData("a.php", "<?php $a = <<<X\n# mutate-disable-line\nX;")]
    [InlineData("a.py", "a = '''\n# mutate-disable-line\n'''")]
    [InlineData("a.py", "a = \"# mutate-disable-line\"")]
    [InlineData("a.s", ".ascii \"# mutate-disable-line\"")]
    [InlineData("a.cs", "// see mutate-disable-line")]
    [InlineData("a.txt", "// mutate-disable-line")]
    public void A_text_that_looks_like_one_is_none(string file, string text) => Read(file, text).ShouldBeEmpty();

    [Theory]
    [InlineData("a.cs", "var a = $\"{b // mutate-disable-line\n}\";")]
    [InlineData("a.cs", "var a = '\"'; // mutate-disable-line")]
    [InlineData("a.fs", "let a' = 'b' // mutate-disable-line")]
    [InlineData("a.js", "const a = b / c; // mutate-disable-line")]
    [InlineData("a.js", "const a = `${`x`}`; // mutate-disable-line")]
    [InlineData("a.tsx", "const a = <p>it's</p>; // mutate-disable-line")]
    [InlineData("a.rs", "fn a<'b>(c: &'b str) {} // mutate-disable-line")]
    [InlineData("a.go", "a := '\"' // mutate-disable-line")]
    [InlineData("a.c", "char a = '\"'; // mutate-disable-line")]
    [InlineData("a.py", "a = f\"{b}\" # mutate-disable-line")]
    [InlineData("a.php", "<?php $a = \"{$b}\"; // mutate-disable-line")]
    [InlineData("a.kt", "val a = \"\"\"\\\"\"\" /* a /* b */ */ // mutate-disable-line")]
    [InlineData("a.java", "char a = '\"'; // mutate-disable-line")]
    public void What_looks_like_the_start_of_a_text_hides_none(string file, string text) => Read(file, text).ShouldBe(["mutate-disable-line 1-1"]);

    [Fact]
    public void CSharps_regions_are_blocks_too_and_others_may_cross_them()
    {
        const string text = """
            #region Anything
            #region MUTATE_DISABLE_LINES arith.* -- why
            code
            #endregion
            // #START MUTATE_DISABLE_LINES
            code
            #endregion
            // #END MUTATE_DISABLE_LINES
            #region mutate_enable_lines
            #endregion
            """;

        Assert.Multiple(
            () => Read("a.cs", text).ShouldBe(["MUTATE_DISABLE_LINES 3-3 arith.* -- why", "MUTATE_DISABLE_LINES 6-7", "MUTATE_ENABLE_LINES 10-9"]),
            () => Read("a.razor", "<p>a</p>\n@code {\n#region MUTATE_DISABLE_LINES\ncode\n#endregion\n}").ShouldBe(["MUTATE_DISABLE_LINES 4-4"]),
            () => Read("a.fs", "#region MUTATE_DISABLE_LINES").ShouldBeEmpty());
    }

    [Fact]
    public void A_comment_over_several_lines_is_about_the_line_after_its_end() =>
        Read("a.cs", "/* mutate-disable-next-line\n arith.* -- for\n a reason */\ncode").ShouldBe(["mutate-disable-next-line 4-4 arith.* -- for a reason"]);

    [Theory]
    [InlineData("// #START MUTATE_DISABLE_LINES\ncode", "1 the #START MUTATE_DISABLE_LINES that starts here has no end: #END MUTATE_DISABLE_LINES is missing.")]
    [InlineData("#region MUTATE_DISABLE_LINES\ncode", "1 the #region MUTATE_DISABLE_LINES that starts here has no end: #endregion is missing.")]
    [InlineData("code\n// #END MUTATE_ENABLE_LINES", "2 #END MUTATE_ENABLE_LINES ends nothing: no #START MUTATE_ENABLE_LINES is open here.")]
    [InlineData("// #START MUTATE_DISABLE_LINES\n// #START MUTATE_ENABLE_LINES\n// #END MUTATE_DISABLE_LINES\n// #END MUTATE_ENABLE_LINES", "3 #END MUTATE_DISABLE_LINES crosses the #START MUTATE_ENABLE_LINES of line 2, which has to end first.")]
    [InlineData("#region MUTATE_DISABLE_LINES\n// #START MUTATE_ENABLE_LINES\n#endregion", "3 #endregion crosses the #START MUTATE_ENABLE_LINES of line 2, which has to end first.")]
    [InlineData("// mutate-disable-next-lines", "1 there is no 'mutate-disable-next-lines'.")]
    [InlineData("// mutate-enable-line", "1 there is no 'mutate-enable-line'.")]
    [InlineData("\n// #START MUTATE_DISABLED_LINES", "2 there is no 'MUTATE_DISABLED_LINES'.")]
    [InlineData("#region MUTATE_DISABLE_LINE\n#endregion", "1 there is no '#region MUTATE_DISABLE_LINE'.")]
    public void What_is_wrong_is_told_with_its_line(string text, string expected) => Problems("a.cs", text).First().ShouldStartWith(expected);

    [Fact]
    public void Nulls_are_refused() => Assert.Multiple(
        () => Should.Throw<ArgumentNullException>(() => SuppressionComments.Read(null!, "")),
        () => Should.Throw<ArgumentNullException>(() => SuppressionComments.Read("", null!)));
}
