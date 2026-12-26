using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp.Tests;

/// <summary>Where in a .razor file a generated render call or node comes from, also when the file and the generated code do not match.</summary>
public sealed class RazorDocumentTests
{
    private const string Path = "/app/T.razor";

    private static SyntaxTree Tree(string code, string path = "T_razor.g.cs") =>
        CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Preview), path, cancellationToken: TestContext.Current.CancellationToken);

    private static RazorDocument Open(string razor, SyntaxTree tree) =>
        RazorDocument.Open(tree, Path, _ => SourceText.From(razor), TestContext.Current.CancellationToken)!;

    /// <summary>
    /// The render calls found for <paramref name="calls"/>, as "kind: text@position". In a call, [[text]] is C# mapped to the
    /// first place where the razor file has that text (or to the place of the "|" before it: [[@|text]]).
    /// </summary>
    private static string[] Calls(string razor, string calls)
    {
        string code = System.Text.RegularExpressions.Regex.Replace(calls, @"\[\[(?:(?<before>[^\]|]*)\|)?(?<text>.*?)\]\]", m =>
        {
            string before = m.Groups["before"].Value, text = m.Groups["text"].Value;
            int start = razor.IndexOf(before + text, StringComparison.Ordinal) + before.Length + 1;
            return $"\n#line (1,{start})-(1,{start + text.Length}) \"{Path}\"\n{text}\n#line hidden\n";
        });
        SyntaxTree tree = Tree("#line hidden\nclass T { void M() {\n" + code + "\n} }");
        RazorDocument document = Open(razor, tree);
        return [.. tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(document.Call).Where(c => c.Kind is not (RenderCallKind.Other or RenderCallKind.Element))
            .Select(c => $"{c.Kind}: {document.Text.ToString(c.Span)}@{c.Span.Start}")];
    }

    private const string P = "__builder.OpenElement(0, \"p\"); ";
    private const string Class = "__builder.AddAttribute(1, \"class\", \"x\"); ";

    [Theory]
    // The name must be in the element's own opening tag.
    [InlineData("<p class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@3")]
    [InlineData("<p class=\"x\">", Class, "")] // outside any element
    [InlineData("<p>a</p> class=\"x\"", P + Class, "")]
    [InlineData("<p title=\"t\">a</p> class=\"x\"", P + Class, "")]
    [InlineData("<p><b class=\"x\"></b></p>", P + Class, "")]
    [InlineData("<p title=\"t\"><b class=\"x\"></b></p>", P + Class, "")]
    [InlineData("<p title=\"a <b\" class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@16")]
    [InlineData("<p title='a <b' class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@16")]
    [InlineData("<p title='\"<b' class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@15")]
    [InlineData("<p title='\"'><b class=\"x\">", P + Class, "")]
    [InlineData("<p title=\"a < b\" data=1<2 class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@26")]
    [InlineData("<p id=\"x\">", P + Class, "")]
    [InlineData("<p class-x=\"1\" class=\"x\">", P + Class, "StaticAttribute: class=\"x\"@15")]
    // Up to the end of its text.
    [InlineData("<p class=\"a b\" id=\"i\">", P + Class, "StaticAttribute: class=\"a b\"@3")]
    [InlineData("<p class='a b' id=\"i\">", P + Class, "StaticAttribute: class='a b'@3")]
    [InlineData("<p class=a id=i>", P + Class, "StaticAttribute: class=a@3")]
    [InlineData("<p class=a>b", P + Class, "StaticAttribute: class=a@3")]
    [InlineData("<p class=>b", P + Class, "StaticAttribute: class=@3")]
    [InlineData("<p class=a/>", P + Class, "StaticAttribute: class=a@3")]
    [InlineData("<p class>", P + Class, "StaticAttribute: class@3")]
    [InlineData("<p class=", P + Class, "StaticAttribute: class=@3")]
    [InlineData("<p class=a", P + Class, "StaticAttribute: class=a@3")]
    [InlineData("<p class=\"a", P + Class, "StaticAttribute: class=\"a@3")]
    [InlineData("<p class=\"@(a ? \"b\" : \"c\")\">", P + "__builder.AddAttribute(1, \"class\", [[a ? \"b\" : \"c\"]]); ", "DynamicAttribute: class=\"@(a ? \"b\" : \"c\")\"@3")]
    [InlineData("<p class=@(a > b)>c", P + "__builder.AddAttribute(1, \"class\", [[a > b]]); ", "DynamicAttribute: class=@(a > b)@3")]
    // A cast is child content only when it is one to a RenderFragment.
    [InlineData("<p class=\"x\">", P + "__builder.AddAttribute(1, \"class\", (object)\"x\"); ", "StaticAttribute: class=\"x\"@3")]
    [InlineData("<p @rendermode=\"Mode\">", P + "__builder.AddComponentRenderMode([[Mode]]); ", "RenderMode: @rendermode=\"Mode\"@3")]
    [InlineData("<p class=\"x\"><b></b>", P + "__builder.OpenElement(1, \"b\"); __builder.CloseElement(); " + Class, "StaticAttribute: class=\"x\"@3")]
    [InlineData("<p class=\"x\">", P + "__builder.CloseElement(); __builder.CloseElement(); " + P + Class, "")] // no second <p
    public void An_attribute_is_found_in_its_own_tag(string razor, string calls, string expected) =>
        Assert.Equal(expected, string.Join("; ", Calls(razor, calls)));

    [Theory]
    [InlineData("<b class=\"x\"></b><b class=\"y\"></b>", "StaticAttribute: class=\"x\"@3; StaticAttribute: class=\"y\"@20")]
    [InlineData("a<b class=\"x\"></b><b class=\"y\"></b>", "StaticAttribute: class=\"x\"@4; StaticAttribute: class=\"y\"@21")]
    public void The_next_element_of_the_same_name_is_the_next_tag(string razor, string expected)
    {
        const string Open = "__builder.OpenElement(0, \"b\"); __builder.AddAttribute(1, \"class\", \"x\"); __builder.CloseElement(); ";
        Assert.Equal(expected, string.Join("; ", Calls(razor, Open + Open)));
    }

    [Theory]
    [InlineData("global::Row")]
    [InlineData("App.Row")]
    [InlineData("Row")]
    public void A_component_is_found_by_the_last_part_of_its_name(string type) =>
        Calls("<Row Title=\"x\" />", $"__builder.OpenComponent<{type}>(0); __builder.AddComponentParameter(1, \"Title\", \"x\"); ").ShouldHaveSingleItem().ShouldBe("Parameter: Title=\"x\"@5");

    [Fact]
    public void A_component_is_found_when_the_file_gives_its_namespace() =>
        Calls("<App.Row Title=\"x\" />", "__builder.OpenComponent<global::App.Row>(0); __builder.AddComponentParameter(1, \"Title\", \"x\"); ")
            .ShouldHaveSingleItem().ShouldBe("Parameter: Title=\"x\"@9");

    [Theory]
    [InlineData("<q class=\"x\">", "__builder.OpenElement(0, \"p\"); ")]
    [InlineData("<p class=\"x\">", "__builder.OpenElement(0, name); ")]
    [InlineData("<p class=\"x\">", "__builder.OpenComponent<int[]>(0); ")]
    public void An_element_that_is_not_in_the_file_has_no_attributes(string razor, string open) =>
        Assert.Empty(Calls(razor, open + Class + "__builder.AddAttribute(2, \"ChildContent\", (RenderFragment)((__builder2) => { })); "));

    [Theory]
    [InlineData("<b>x</b> or <b>x</b>", "__builder.AddMarkupContent(0, \"<b>x</b>\\n\"); __builder.AddMarkupContent(1, \" <b>x</b>\"); ", "StaticMarkup: <b>x</b>@0; StaticMarkup: <b>x</b>@12")]
    [InlineData("@* <b>x</b> *@ @Count <b>x</b>", "__builder.AddContent(0, [[Count]]); __builder.AddMarkupContent(1, \"<b>x</b>\"); ", "Output: @Count@15; StaticMarkup: <b>x</b>@22")]
    [InlineData("<p><b>x</b> <b>x</b>", P + "__builder.AddMarkupContent(0, \"<b>x</b>\"); __builder.OpenElement(1, \"q\"); __builder.AddMarkupContent(2, \"<b>x</b>\"); ", "StaticMarkup: <b>x</b>@3; StaticMarkup: <b>x</b>@12")]
    [InlineData("@A <b>x</b> <b>x</b>", "__builder.AddContent(0, [[A]]); __builder.AddMarkupContent(1, \"<b>x</b>\"); __builder.AddContent(2, [[A]]); __builder.AddMarkupContent(3, \"<b>x</b>\"); ", "Output: @A@0; StaticMarkup: <b>x</b>@3; Output: @A@0; StaticMarkup: <b>x</b>@12")]
    // Written another way: its first tag or word marks the place.
    [InlineData("<h1 class='x'>Hi</h1><h1>", "__builder.AddMarkupContent(0, \"<h1 class=\\\"x\\\">Hi</h1>\"); ", "StaticMarkup: <h1@0")]
    [InlineData("a b\tc a", "__builder.AddMarkupContent(0, \"b c\"); ", "StaticMarkup: b@2")]
    [InlineData("a b", "__builder.AddMarkupContent(0, \"c d\"); __builder.AddMarkupContent(0, \"<!--a-->\"); __builder.AddMarkupContent(0, \" \"); __builder.AddMarkupContent(0, text); ", "")]
    [InlineData("<b>x</b>", "other.AddMarkupContent(0, \"<b>x</b>\"); __builder.Missing(0, \"<b>x</b>\"); __builder.AddContent(0); __builder.AddContent(Count); __builder.AddAttribute(1); ", "")]
    public void Static_text_is_found_after_what_came_before(string razor, string calls, string expected) =>
        Assert.Equal(expected, string.Join("; ", Calls(razor, calls)));

    [Theory]
    [InlineData("@Count", "@|Count", "@Count@0")]
    [InlineData("x@Count", "@|Count", "@Count@1")]
    [InlineData("@(Count)", "(|Count", "@(Count)@0")]
    [InlineData("x@(Count) y", "(|Count", "@(Count)@1")]
    [InlineData("@(Count + 1)", "(|Count", "Count@2")]
    [InlineData("@(Count", "(|Count", "Count@2")]
    [InlineData("x(Count)", "(|Count", "Count@2")]
    [InlineData("(Count)", "(|Count", "Count@1")]
    [InlineData("@xCount)", "x|Count", "Count@2")]
    [InlineData("Count)", "Count", "Count@0")]
    [InlineData("xCount", "x|Count", "Count@1")]
    public void An_output_includes_its_at_sign(string razor, string mapped, string expected) =>
        Assert.Equal("Output: " + expected, Assert.Single(Calls(razor, $"__builder.AddContent(0, [[{mapped}]]); ")));

    private const string Row = "__builder.OpenComponent<App.Row>(0); ";
    private const string Title = "__builder.AddComponentParameter(1, nameof(App.Row.[[Title]]), ";
    private const string Footer = "__builder.AddAttribute(1, \"Footer\", (RenderFragment)((__builder2) => { })); ";

    [Theory]
    [InlineData("<Row Title=\"a b\" />", Title + "\"a b\"); ", "Parameter: Title=\"a b\"@5")]
    [InlineData("<Row Title=a/2>", Title + "[[a/2]]); ", "Parameter: Title=a/2@5")]
    [InlineData("<Row Title", Title + "true); ", "Parameter: Title@5")]
    [InlineData("<Row Title=", Title + "true); ", "Parameter: Title=@5")]
    [InlineData("<Row Title=\"a", Title + "\"a\"); ", "Parameter: Title=\"a@5")]
    [InlineData("<Row OnClose=\"Close\">", "__builder.AddComponentParameter(1, \"OnClose\", EventCallback.Factory.Create(this, [[=\"|Close]])); ", "EventHandler: OnClose=\"Close\"@5")]
    [InlineData("<Row><Footer>f</Footer></Row>", Footer, "ChildContent: <Footer@5")]
    [InlineData("<Row Title=\"see Footer here\"><Footer>f</Footer></Row>", Footer, "ChildContent: <Footer@29")]
    [InlineData("<Row>f</Row><Row><Footer>f</Footer></Row>", Footer, "ChildContent: <Row@0")]
    [InlineData("x<Row>f</Row>", Footer, "ChildContent: <Row@1")]
    [InlineData("<Row>f", Footer, "ChildContent: <Row@0")]
    public void A_component_has_parameters_and_content(string razor, string calls, string expected) =>
        Assert.Equal(expected, string.Join("; ", Calls(razor, Row + calls)));

    [Theory]
    [InlineData("#pragma checksum \"/app/T.razor\" \"{8829d00f-11b8-4213-878b-770e8597ac16}\" \"00\"\n#line 1 \"/app/U.razor\"\nclass C;", "T_razor.g.cs", "/app/T.razor")]
    [InlineData("#line 1 \"/app/T.RAZOR\"\nclass C;", "T_razor.decl.g.cs", "/app/T.RAZOR")]
    [InlineData("#nullable enable\n#line (1,1)-(1,2) \"/app/T.razor\"\nclass C;", "T_RAZOR.G.CS", "/app/T.razor")]
    [InlineData("#line 1 \"_Imports.razor\"\nclass C;", "T_razor.g.cs", null)]
    [InlineData("#line 1 \"C:\\app\\_imports.razor\"\nclass C;", "T_razor.g.cs", null)]
    [InlineData("#line 1 \"T.cshtml\"\nclass C;", "T_razor.g.cs", null)]
    [InlineData("#line 1 \"/app/My_Imports.razor\"\nclass C;", "T_razor.g.cs", "/app/My_Imports.razor")]
    [InlineData("#line 1 \"/app/T.cshtml\"\nclass C;", "T_cshtml.g.cs", "/app/T.cshtml")]
    [InlineData("#line 1 \"/app/T.razor\"\nclass C;", "T_cshtml.g.cs", null)]
    [InlineData("#line 1 \"/app/_ViewImports.cshtml\"\nclass C;", "T_cshtml.g.cs", null)]
    [InlineData("#line 1 \"/app/_ViewStart.cshtml\"\nclass C;", "T_cshtml.g.cs", "/app/_ViewStart.cshtml")]
    [InlineData("class C;", "T_razor.g.cs", null)]
    [InlineData("#line 1 \"/app/T.razor\"\nclass C;", "T.cs", null)]
    public void The_razor_file_is_the_first_one_named_that_is_not_the_imports(string code, string path, string? expected) =>
        Assert.Equal(expected, RazorDocument.SourcePath(Tree(code, path), TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("#line (1,2)-(1,6) \"/app/T.razor\"", "@Name", 1)]
    [InlineData("#line (1,2)-(1,6) \"/APP/t.razor\"", "@Name", 1)] // paths on Windows ignore case
    [InlineData("#line (1,2)-(1,6) \"/app/U.razor\"", "@Name", null)]
    [InlineData("#line (1,2)-(1,6) \"/app/T.razor\"", "@Text", null)] // the file changed since
    [InlineData("#line (1,2)-(1,6) \"/app/T.razor\"", "@Na", null)]
    [InlineData("#line (2,1)-(2,5) \"/app/T.razor\"", "@Name", null)]
    [InlineData("#line (3,1)-(3,5) \"/app/T.razor\"", "@Name", null)]
    public void Code_is_mapped_only_where_the_file_has_its_text(string directive, string razor, int? start)
    {
        SyntaxTree tree = Tree($"class T {{ object M() =>\n{directive}\nName\n#line hidden\n; }}");
        SyntaxNode name = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Single().Expression;

        Assert.Equal(start is { } at ? new TextSpan(at, 4) : null, Open(razor, tree).Map(name));
    }

    [Fact]
    public void Hidden_code_is_never_mapped()
    {
        // Name is on the second line after the directive, as in the file.
        SyntaxTree tree = Tree("class T { object M() =>\n#line 1 \"/app/T.razor\"\n\n#line hidden\nName\n; }");
        SyntaxNode name = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<ArrowExpressionClauseSyntax>().Single().Expression;

        Assert.Null(Open("Name\nName\nName\nName\nName\nName\nName", tree).Map(name));
    }

    [Fact]
    public void Code_that_the_file_has_in_another_order_is_not_mapped()
    {
        SyntaxTree tree = Tree($"class T {{ object M() =>\n#line (1,3)-(1,4) \"{Path}\"\na\n#line hidden\n+\n#line (1,2)-(1,3) \"{Path}\"\nb\n#line hidden\n; }}");
        SyntaxNode sum = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<BinaryExpressionSyntax>().Single();

        Assert.Null(Open("xba", tree).Map(sum));
    }

    [Fact]
    public void Reading_the_calls_can_be_cancelled() =>
        Assert.ThrowsAny<OperationCanceledException>(() => RazorDocument.Open(Tree("class T;"), Path, _ => SourceText.From("x"), new CancellationToken(canceled: true)));

    [Fact]
    public void A_missing_file_has_no_document() =>
        Assert.Null(RazorDocument.Open(Tree("class T;"), Path, _ => null, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("<p>a</p>", "__builder.OpenElement(0, \"p\");", "<p@0")]
    [InlineData("<x.p>a</x.p><p>", "__builder.OpenElement(0, \"p\");", "<p@12")]
    [InlineData("<p.Row>a</p.Row>", "__builder.OpenComponent<global::App.p.Row>(0);", "")]
    [InlineData("<Row>a</Row>", "__builder.OpenComponent<global::App.Row>(0);", "")]
    public void Only_elements_are_elements(string razor, string call, string expected)
    {
        SyntaxTree tree = Tree("class T { void M() { " + call + " } }");
        RazorDocument document = Open(razor, tree);

        string.Join("; ", tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(document.Call).Where(c => c.Kind == RenderCallKind.Element).Select(c => $"{document.Text.ToString(c.Span)}@{c.Span.Start}")).ShouldBe(expected);
    }
}
