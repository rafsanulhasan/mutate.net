using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// Which parts of a <c>.cshtml</c> file are found, and where, for code as the Razor source generator writes it and for code that does
/// not match the file. RazorPagesMutantListTests reads a whole real page.
/// </summary>
public sealed class RazorViewPartTests
{
    private const string Path = "/app/T.cshtml";

    private const string Tag = "__tagHelperExecutionContext";

    private static RazorDocument Open(string page, string members, out SyntaxNode root, CancellationToken cancellationToken)
    {
        // [[text]] is C# mapped to the first place where the page has that text, [[@|text]] to the place after the "@" before it.
        string code = System.Text.RegularExpressions.Regex.Replace(members, @"\[\[(?:(?<before>[^\]|]*)\|)?(?<text>.*?)\]\]", m =>
        {
            string before = m.Groups["before"].Value, text = m.Groups["text"].Value;
            int start = page.IndexOf(before + text, StringComparison.Ordinal) + before.Length + 1;
            return $"\n#line (1,{start})-(1,{start + text.Length}) \"{Path}\"\n{text}\n#line hidden\n";
        });
        SyntaxTree tree = CSharpSyntaxTree.ParseText(
            $"#line hidden\nclass T {{\n{code}\n}}\n#line 1 \"{Path}\"\n#line hidden\n", new CSharpParseOptions(LanguageVersion.Preview), "T_cshtml.g.cs", cancellationToken: TestContext.Current.CancellationToken);
        root = tree.GetRoot(TestContext.Current.CancellationToken);
        return RazorDocument.Open(tree, Path, _ => SourceText.From(page), cancellationToken)!;
    }

    /// <summary>The parts as "kind: text@position", with how many statements they take when it is not one, and the HTML left without it.</summary>
    private static string Members(string page, string members)
    {
        RazorDocument document = Open(page, members, out SyntaxNode root, TestContext.Current.CancellationToken);
        return string.Join("; ", root.DescendantNodes().OfType<StatementSyntax>().SelectMany(document.Views).Select(p =>
            $"{p.Kind}: {page.Substring(p.Span.Start, p.Span.Length)}@{p.Span.Start}"
            + (p.Statements.Count == 1 ? "" : $" ({p.Statements.Count})")
            + (p.Rest is null ? "" : $" leaves {p.Rest.DescendantNodes().OfType<LiteralExpressionSyntax>().Single().Token.Text}")));
    }

    private static string Parts(string page, string body) => Members(page, $"async Task ExecuteAsync() {{\n{body}\n}}");

    private static string Element(string name, string content, string statements) =>
        $"{Tag} = __tagHelperScopeManager.Begin(\"{name}\", 0, \"id\", async() => {{ {content} }}); {statements} {Tag} = __tagHelperScopeManager.End(); ";

    private static string Helper(string type) => $"__{type} = CreateTagHelper<global::App.{type}>(); {Tag}.Add(__{type}); ";

    [Theory]
    [InlineData("a", "WriteLiteral(\"a\");", "Text: a@0 leaves \"\"")]
    [InlineData("a<b>a", "WriteLiteral(\"a\"); WriteLiteral(\"<b>\"); WriteLiteral(\"a\");", "Text: a@0 leaves \"\"; Text: a@4 leaves \"\"")]
    [InlineData("a a", "WriteLiteral(\"a\"); WriteLiteral(\"a\");", "Text: a@0 leaves \"\"; Text: a@2 leaves \"\"")]
    [InlineData("x <b id=1 c>y", "WriteLiteral(\"x <b id=1 c>y\");", "Text: x@0 leaves \" <b id=1 c>y\"; StaticAttribute: id=1@5 leaves \"x <b c>y\"; StaticAttribute: c@10 leaves \"x <b id=1>y\"; Text: y@12 leaves \"x <b id=1 c>\"")]
    // Not as the page has it: what it opens and closes counts.
    [InlineData("<p a='1'>b</p>", "WriteLiteral(\"<p a=\\\"1\\\"\"); WriteLiteral(\">b\");", "Text: b@9 leaves \">\"")]
    [InlineData("@* a *@ a", "WriteLiteral(\"a\");", "Text: a@8 leaves \"\"")]
    // Text stands after the C# before it.
    [InlineData("@x x", "Write([[@|x]]); WriteLiteral(\"x\");", "Output: @x@0; Text: x@3 leaves \"\"")]
    [InlineData("@if (x) { x }", "if ([[(|x]]) { WriteLiteral(\"x\"); }", "Text: x@10 leaves \"\"")]
    [InlineData("@if (\"x\") { x }", "if ([[(|\"x\"]]) { WriteLiteral(\"x\"); }", "Text: x@12 leaves \"\"")]
    [InlineData("@switch (x) { case 1: x }", "switch ([[(|x]]) { case 1: WriteLiteral(\"x\"); break; }", "Text: x@22 leaves \"\"")]
    [InlineData("@x", "Write(); Write(1, 2); Write(RenderBody()); WriteLiteral(x); WriteLiteral(); Other(\"x\"); this.WriteLiteral(\"x\");", "")]
    public void Text_and_output(string page, string body, string expected) => Parts(page, body).ShouldBe(expected);

    [Theory]
    // C# of @functions stands after the page's own code, whatever its place in the file.
    [InlineData("x @a x @b x", "void B() { Write([[b]]); WriteLiteral(\"x\"); } void A() { Write([[a]]); WriteLiteral(\"x\"); }", "Output: @b@7; Text: x@10 leaves \"\"; Output: @a@2; Text: x@5 leaves \"\"")]
    [InlineData("a x x", "void A() { Write([[a]]); WriteLiteral(\"x\"); } async Task ExecuteAsync() { WriteLiteral(\"x\"); }", "Output: a@0; Text: x@4 leaves \"\"; Text: x@2 leaves \"\"")]
    [InlineData("a x b x c x", "void B() { Write([[b]]); WriteLiteral(\"x\"); } void A() { Write([[a]]); WriteLiteral(\"x\"); Late([[c]]); }", "Output: b@4; Text: x@10 leaves \"\"; Output: a@0; Text: x@2 leaves \"\"")]
    [InlineData("a x x", "void None() { WriteLiteral(\"x\"); } void A() { Write([[a]]); WriteLiteral(\"x\"); }", "Text: x@4 leaves \"\"; Output: a@0; Text: x@2 leaves \"\"")]
    // Each starts in text.
    [InlineData("<p a= x", "async Task ExecuteAsync() { WriteLiteral(\"<p a=\"); } void A() { WriteLiteral(\"x\"); }", "Text: x@6 leaves \"\"")]
    [InlineData("<p a=\"x", "async Task ExecuteAsync() { WriteLiteral(\"<p a=\\\"\"); } void A() { WriteLiteral(\"x\"); }", "Text: x@6 leaves \"\"")]
    [InlineData("<!-- x", "async Task ExecuteAsync() { WriteLiteral(\"<!--\"); } void A() { WriteLiteral(\"x\"); }", "Text: x@5 leaves \"\"")]
    [InlineData("<script>x", "async Task ExecuteAsync() { WriteLiteral(\"<script>\"); } void A() { WriteLiteral(\"x\"); }", "Text: x@8 leaves \"\"")]
    public void Methods_are_read_in_the_order_of_the_file(string page, string members, string expected) => Members(page, members).ShouldBe(expected);

    [Theory]
    [InlineData("<p class=\"@x\">", "\"class\", \" class=\\\"\", 2, \"\\\"\", 12, 1", "WriteAttributeValue(\"\", 10, [[x]], 10, 2, false); EndWriteAttribute();", "DynamicAttribute: class=\"@x\"@3 (3)")]
    [InlineData("a=x", "\"a\", \"a=\", 0, \"\", 3, 1", "EndWriteAttribute();", "DynamicAttribute: a=x@0 (2)")]
    [InlineData("x", "\"a\", \"\", 0, \"x\", 0, 1", "EndWriteAttribute();", "DynamicAttribute: x@0 (2)")]
    [InlineData("<p a='x'", "\"a\", \" a='\", 2, \"'\", 7, 1", "EndWriteAttribute(); Other();", "DynamicAttribute: a='x'@3 (2)")]
    [InlineData("<p a='x'", "\"a\", \" a='\", 2, \"'\", 7, 1", "Other();", "DynamicAttribute: a='x'@3 (2)")]
    [InlineData("<p a='x'", "\"a\", \" a='\", 2, \"'\", 7, 1", "", "DynamicAttribute: a='x'@3")]
    // The file is not the one the code was made from.
    [InlineData("<p b='x'", "\"a\", \" a='\", 2, \"'\", 7, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a=\"x\"", "\"a\", \" a=\", 2, \"'\", 7, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", \" a='\", -1, \"'\", 7, 1", "EndWriteAttribute();", "")]
    [InlineData("'  a='", "\"a\", \" a='\", 2, \"'\", 0, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x", "\"a\", \" a='\", 2, \"'\", 7, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x", "\"a\", \" a='\", 2, \"'\", 8, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", \" a='\", 2, \"'\"", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", \" a='\"", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\"", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", \" a='\", 2, suffix, 7, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", prefix, 2, \"'\", 7, 1", "EndWriteAttribute();", "")]
    [InlineData("<p a='x'", "\"a\", \" a='\", start, \"'\", 7, 1", "EndWriteAttribute();", "")]
    public void Attributes_with_code(string page, string arguments, string rest, string expected) =>
        Parts(page, $"BeginWriteAttribute({arguments}); {rest}").ShouldBe(expected);

    [Theory]
    // By its place, and by the C# in it when that is not known.
    [InlineData("<p a='x'>x", "BeginWriteAttribute(\"a\", \" a='\", 2, \"'\", 7, 1); EndWriteAttribute(); WriteLiteral(\"x\");", "DynamicAttribute: a='x'@3 (2); Text: x@9 leaves \"\"")]
    [InlineData("<p a='x'>x", "BeginWriteAttribute(\"b\"); WriteAttributeValue([['|x]]); EndWriteAttribute(); WriteLiteral(\"x\");", "Text: x@9 leaves \"\"")]
    [InlineData("@section a { a }", "DefineSection(\"a\", async() => { WriteLiteral(\"a\"); });", "Section: @section a@0; Text: a@13 leaves \"\"")]
    [InlineData("@section ab { a }", "DefineSection(\"a\", async() => { WriteLiteral(\"a\"); });", "Text: a@9 leaves \"\"")]
    [InlineData("<p b= c", "WriteLiteral(\"<p b=\"); DefineSection(\"a\", async() => { WriteLiteral(\"c\"); });", "Text: c@6 leaves \"\"")]
    [InlineData("@section a { a }", "DefineSection(name, async() => { WriteLiteral(\"{ a\"); });", "Text: { a@11 leaves \"\"")]
    public void What_follows_an_attribute_or_a_section(string page, string body, string expected) => Parts(page, body).ShouldBe(expected);

    [Theory]
    [InlineData("BodyTagHelper", false)]
    [InlineData("HeadTagHelper", false)]
    [InlineData("OptionTagHelper", false)]
    [InlineData("RenderAtEndOfFormTagHelper", false)]
    [InlineData("UrlResolutionTagHelper", false)]
    [InlineData("OwnTagHelper", true)]
    public void Tag_helpers_that_nobody_asked_for_do_not_count(string helper, bool found) =>
        Parts("<p>", Element("p", "", Helper(helper))).ShouldBe(found ? "TagHelper: <p@0" : "");

    public static TheoryData<string, string, string> Elements => new()
    {
        // Its content stands after its tag, and starts in text; so does what follows it.
        { "<p a=\"x\">x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@9 leaves \"\"" },
        { "<p a='x'>x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@9 leaves \"\"" },
        { "<p a=\"'\" b=\"x\">x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@15 leaves \"\"" },
        { "<p a=\">x\">x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@10 leaves \"\"" },
        { "<p a=\">x\" b='>x'>x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@17 leaves \"\"" },
        { "<p>>", Element("p", "WriteLiteral(\">\");", ""), "Text: >@3 leaves \"\"" },
        { "<p a=\"x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@6 leaves \"\"" },
        { "<p a x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@5 leaves \"\"" },
        { "<b c= <p>x", "WriteLiteral(\"<b c=\"); " + Element("p", "WriteLiteral(\"x\");", ""), "Text: x@9 leaves \"\"" },
        { "<p><b c=x", Element("p", "WriteLiteral(\"<b c=\");", "") + "WriteLiteral(\"x\");", "Text: x@8 leaves \"\"" },
        { "<p-q><p>x", Element("p", "WriteLiteral(\"x\");", ""), "Text: x@8 leaves \"\"" },
        // Not in the page, or its name is not known: its tag helpers are nowhere, and C# of its attributes says nothing about the place.
        { "<q>x@v", Element("p", "", Helper("OwnTagHelper") + "y.Z = [[@|v]];") + "WriteLiteral(\"x\");", "Text: x@3 leaves \"\"" },
        { "1 < 2 <mutate.net>", $"{Tag} = __tagHelperScopeManager.Begin(name, 0, \"id\", async() => {{ }}); {Helper("OwnTagHelper")} {Tag} = __tagHelperScopeManager.End();", "" },
        // Several tag helpers; one that was added without being made here.
        { "<p>", Element("p", "", Helper("OwnTagHelper") + Helper("BodyTagHelper")), "TagHelper: <p@0 (2)" },
        { "<p>", Element("p", "", $"{Tag}.Add(__OwnTagHelper);"), "" },
        { "<p>", Element("p", "", $"other.Add(1); {Tag}.Other(1); Other(1); if (a) {{ }}" + Helper("OwnTagHelper")), "TagHelper: <p@0" },
        // A partial, with others beside it, without the statement that writes it, and with one after the element.
        { "<partial>", Element("partial", "", Helper("PartialTagHelper") + "Write(1);"), "Partial: <partial@0" },
        { "<partial>", Element("partial", "", Helper("OwnTagHelper") + Helper("PartialTagHelper") + "Write(1);"), "Partial: <partial@0" },
        { "<partial>", Element("partial", "", Helper("PartialTagHelper")) + "Write(1);", "TagHelper: <partial@0" },
        { "<vc:cart>", Element("vc:cart", "", Helper("OwnTagHelper") + "Write(1);"), "Partial: <vc:cart@0" },
        { "<vcart>", Element("vcart", "", Helper("OwnTagHelper") + "Write(1);"), "TagHelper: <vcart@0" },
        // Two attributes with code after each other, with the C# of the last value holding quotes.
        {
            "<p a=\"@x y\" b=\"@(\"1\") @(\"2\")\">",
            Element("p", "", $"BeginAddHtmlAttributeValues({Tag}, \"a\", 2, 0); AddHtmlAttributeValue(1, [[x]]); AddHtmlAttributeValue(2); EndAddHtmlAttributeValues({Tag}); "
                + $"BeginAddHtmlAttributeValues({Tag}, \"b\", 2, 0); AddHtmlAttributeValue([[\"1\"]]); AddHtmlAttributeValue([[\"2\"]]); AddHtmlAttributeValue(3); EndAddHtmlAttributeValues({Tag}); Other();"),
            "DynamicAttribute: a=\"@x y\"@3 (4); DynamicAttribute: b=\"@(\"1\") @(\"2\")\"@12 (5)"
        },
        { "<p a=\"x\">", Element("p", "", $"BeginAddHtmlAttributeValues({Tag}, \"c\", 1, 0); EndAddHtmlAttributeValues({Tag});"), "" },
        // Properties: what was set before belongs to the attribute, but nothing else that is assigned.
        { "<p a=1 b=2>", Element("p", "", Helper("OwnTagHelper") + $"other = 5; __OwnTagHelper.A = 1; {Tag}.AddTagHelperAttribute(\"a\", 1); __OwnTagHelper.B[\"b\"] = 2; {Tag}.AddTagHelperAttribute(\"b\", 2);"), "TagHelper: <p@0; TagHelperAttribute: a=1@3 (2); TagHelperAttribute: b=2@7 (2)" },
        { "<p a=1>", Element("p", "", Helper("OwnTagHelper") + $"__OwnTagHelper.A = 1; {Tag}.AddTagHelperAttribute(\"a\", 1);"), "TagHelper: <p@0" },
        { "<p a b>", Element("p", "", $"{Tag}.AddTagHelperAttribute(\"a\", 1); {Tag}.AddTagHelperAttribute(\"b\", 1);"), "TagHelperAttribute: a@3; TagHelperAttribute: b@5" },
        // The first one that is set decides whose attribute it is.
        { "<p method=1>", Element("p", "", $"__x_FormTagHelper.Method = 1; __x_OwnTagHelper.Method = 1; {Tag}.AddTagHelperAttribute(\"method\", 1);"), "" },
        { "<p method=1>", Element("p", "", $"__x_OwnTagHelper.Method = 1; __x_FormTagHelper.Method = 1; {Tag}.AddTagHelperAttribute(\"method\", 1);"), "TagHelperAttribute: method=1@3 (3)" },
        // A second tag helper takes the value of the first, or the same static attribute; equal values are not enough.
        { "<p a=1 b=2>", Element("p", "", $"__x_A.V = 1; {Tag}.AddTagHelperAttribute(\"a\", 1); __x_B.V = __x_A.V; __x_B.W = 1; {Tag}.AddTagHelperAttribute(\"b\", 1);"), "TagHelperAttribute: a=1@3 (3); TagHelperAttribute: b=2@7 (2)" },
        { "<p a=1 b=2>", Element("p", "", $"__x_A.V = (string)f.Value; {Tag}.AddTagHelperAttribute(\"a\", 1); __x_B.V = (string)f.Value; __x_B.W = (string)g.Value; {Tag}.AddTagHelperAttribute(\"b\", 1);"), "TagHelperAttribute: a=1@3 (3); TagHelperAttribute: b=2@7 (2)" },
    };

    [Theory]
    [MemberData(nameof(Elements))]
    public void Elements_with_tag_helpers(string page, string body, string expected) => Parts(page, body).ShouldBe(expected);

    /// <summary>A plain attribute of an element with tag helpers has its name in a static field.</summary>
    [Fact]
    public void Attributes_without_code()
    {
        const string fields = "static readonly object __tagHelperAttribute_0 = new TagHelperAttribute(\"a\", \"1\"), __tagHelperAttribute_1 = Make(\"b\"), __tagHelperAttribute_2 = new TagHelperAttribute(name), other = new TagHelperAttribute(\"c\");";
        string adds = string.Concat(new[] { "__tagHelperAttribute_0", "__tagHelperAttribute_1", "__tagHelperAttribute_2", "other", "missing", "f()" }.Select(f => $"{Tag}.AddHtmlAttribute({f}); "));

        Members("<p a=1 b=2 c=3 mutate.net>", $"{fields} async Task ExecuteAsync() {{ {Element("p", "", adds)} }}").ShouldBe("StaticAttribute: a=1@3");
    }

    [Fact]
    public void Reading_a_page_can_be_stopped() =>
        Should.Throw<OperationCanceledException>(() => Open("a", "void M() { }", out _, new CancellationToken(canceled: true)));
}
