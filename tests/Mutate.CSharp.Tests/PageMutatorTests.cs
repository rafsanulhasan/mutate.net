using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using MutateNet.CSharp.Mutators;
using MutateNet.CSharp.Mutators.Playwright;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// The playwright.page.* mutants of single elements and attributes, from render calls as the Razor source generator writes them.
/// RazorMutantListTests has those of a whole component.
/// </summary>
public sealed class PageMutatorTests
{
    private const string Path = "/app/T.razor";

    /// <summary>The mutants as "id: shown (what the file has there)", with the arguments that the changed or added call ends with.</summary>
    private static string[] Mutants(string razor, string calls)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText($"class T {{ void M() {{ {calls} }} }}\n#line 1 \"{Path}\"\n#line hidden\n", new CSharpParseOptions(LanguageVersion.Preview), "T_razor.g.cs", cancellationToken: TestContext.Current.CancellationToken);
        RazorDocument document = RazorDocument.Open(tree, Path, _ => SourceText.From(razor), TestContext.Current.CancellationToken)!;
        var output = new List<(MutationCandidate Candidate, TextSpan Span)>();
        foreach (ExpressionStatementSyntax statement in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<ExpressionStatementSyntax>())
        {
            new PageMutator().Mutate(statement, document, null!, output, TestContext.Current.CancellationToken);
        }

        return [.. output.Select(m => $"{m.Candidate.MutatorId["playwright.page.".Length..]}: {m.Candidate.Shown} ({razor.Substring(m.Span.Start, m.Span.Length)}@{m.Span.Start}) "
            + ((StatementSyntax)m.Candidate.Replacement).DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Last().ArgumentList)];
    }

    private static string Open(string name) => $"__builder.OpenElement(0, \"{name}\"); ";

    private static string Attribute(string name, string value) => $"__builder.AddAttribute(1, \"{name}\", {value}); ";

    private static string Hide(string name) => $"hide-element: <{name} style=\"display:none!important\" (<{name}@0) (0,\"style\",\"display:none!important\")";

    [Theory]
    [InlineData("a")]
    [InlineData("button")]
    [InlineData("dialog")]
    [InlineData("h1")]
    [InlineData("h2")]
    [InlineData("h3")]
    [InlineData("h4")]
    [InlineData("h5")]
    [InlineData("h6")]
    [InlineData("img")]
    [InlineData("input")]
    [InlineData("label")]
    [InlineData("li")]
    [InlineData("output")]
    [InlineData("p")]
    [InlineData("select")]
    [InlineData("summary")]
    [InlineData("td")]
    [InlineData("textarea")]
    [InlineData("th")]
    [InlineData("P")]
    public void What_people_read_or_use_is_hidden(string name) => Mutants($"<{name}>", Open(name)).ShouldContain(Hide(name));

    [Theory]
    [InlineData("div")]
    [InlineData("section")]
    [InlineData("ul")]
    public void A_box_is_not(string name) => Mutants($"<{name}>", Open(name)).ShouldBeEmpty();

    [Theory]
    [InlineData("alt")]
    [InlineData("aria-label")]
    [InlineData("aria-labelledby")]
    [InlineData("data-testid")]
    [InlineData("for")]
    [InlineData("placeholder")]
    [InlineData("role")]
    [InlineData("title")]
    [InlineData("Title")]
    public void A_box_with_a_name_is_hidden_and_its_name_changes(string attribute) =>
        Mutants($"<div {attribute}=\"x\">", Open("div") + Attribute(attribute, "\"x\"")).ShouldBe(
            [Hide("div"), $"change-label: {attribute}=\"mutated\" ({attribute}=\"x\"@5) (1, \"{attribute}\", \"mutated\")"]);

    [Theory]
    [InlineData("button", true)]
    [InlineData("input", true)]
    [InlineData("select", true)]
    [InlineData("textarea", true)]
    [InlineData("a", false)]
    public void Controls_are_disabled(string name, bool control)
    {
        string disabled = $"disable-control: <{name} disabled (<{name}@0) (0,\"disabled\",true)";

        string[] mutants = Mutants($"<{name}>", Open(name));
        string[] off = Mutants($"<{name} disabled>", Open(name) + Attribute("disabled", "true"));

        Assert.Multiple(() => mutants.Contains(disabled).ShouldBe(control), () => off.ShouldNotContain(disabled), () => off.ShouldContain(Hide(name)));
    }

    [Theory]
    [InlineData("button", "span")]
    [InlineData("h1", "div")]
    [InlineData("h6", "div")]
    public void An_element_loses_its_role_unless_it_was_given_one(string name, string other)
    {
        string lost = $"lose-role: <{other} (<{name}@0) (0, \"{other}\")";

        Assert.Multiple(
            () => Mutants($"<{name}>", Open(name)).ShouldContain(lost),
            () => Mutants($"<{name} role=\"tab\">", Open(name) + Attribute("role", "\"tab\"")).ShouldNotContain(lost));
    }

    [Fact]
    public void A_hidden_input_stays_as_it_is() => Assert.Multiple(
        () => Mutants("<input type=\"hidden\" title=\"x\">", Open("input") + Attribute("type", "\"hidden\"") + Attribute("title", "\"x\"")).ShouldBe(["change-label: title=\"mutated\" (title=\"x\"@21) (1, \"title\", \"mutated\")"]),
        () => Mutants("<input type=\"text\">", Open("input") + Attribute("type", "\"text\"")).Length.ShouldBe(2),
        () => Mutants("<input kind=\"hidden\">", Open("input") + Attribute("kind", "\"hidden\"")).Length.ShouldBe(2),
        () => Mutants("<p type=\"hidden\">", Open("p") + Attribute("type", "\"hidden\"")).ShouldBe([Hide("p")]));

    [Fact]
    public void An_element_with_a_style_gets_the_hidden_attribute() => Assert.Multiple(
        () => Mutants("<p style=\"x\">", Open("p") + Attribute("style", "\"x\"")).ShouldBe(["hide-element: <p hidden (<p@0) (0,\"hidden\",true)"]),
        () => Mutants("<p style=\"x\" hidden>", Open("p") + Attribute("style", "value") + Attribute("hidden", "false")).ShouldBeEmpty());

    [Theory]
    // Calls that belong to the opening tag, between its attributes.
    [InlineData("__builder.SetKey(1);", false)]
    [InlineData("__builder.SetUpdatesAttributeName(\"x\");", false)]
    [InlineData("__builder.AddEventPreventDefaultAttribute(1, \"onclick\", true);", false)]
    [InlineData("__builder.AddEventStopPropagationAttribute(1, \"onclick\", true);", false)]
    [InlineData("__builder.AddAttribute(1, name, \"x\");", false)]
    // The attributes after these are of another element, or not certain.
    [InlineData("__builder.OpenElement(1, \"b\");", true)]
    [InlineData("__builder.AddContent(1, \"x\");", true)]
    [InlineData("if (a) { }", true)]
    [InlineData("Other();", true)]
    public void Attributes_count_up_to_the_end_of_the_opening_tag(string between, bool ends) =>
        Mutants("<p style=\"x\">", Open("p") + between + Attribute("style", "\"x\"")).Contains(Hide("p")).ShouldBe(ends);

    [Fact]
    public void Attributes_with_unknown_names_leave_the_element_as_it_is() =>
        Mutants("<p @attributes=\"All\">", Open("p") + "__builder.AddMultipleAttributes(1, All); ").ShouldBeEmpty();

    [Theory]
    [InlineData("<a href=\"/x\">", "a", "\"/x\"", true)]
    [InlineData("<A HREF=\"/x\">", "A", "\"/x\"", true)]
    [InlineData("<a href=\"#x\">", "a", "\"#x\"", false)]
    [InlineData("<a href=\"\">", "a", "\"\"", false)]
    [InlineData("<link href=\"/x\">", "link", "\"/x\"", false)]
    [InlineData("<a rel=\"/x\">", "a", "\"/x\"", false)]
    public void A_link_leads_nowhere(string razor, string element, string value, bool broken)
    {
        string attribute = Regex.Match(razor, @"\s([\w]+)=").Groups[1].Value;

        string[] mutants = Mutants(razor, Open("b") + Open(element) + Attribute(attribute, value) + Open(element == "a" ? "link" : "a"));

        mutants.Where(m => m.StartsWith("break-link", StringComparison.Ordinal)).ShouldBe(
            broken ? [$"break-link: {attribute}=\"javascript:void(0)\" ({attribute}=\"/x\"@3) (1, \"{attribute}\", \"javascript:void(0)\")"] : []);
    }

    [Fact]
    public void A_link_attribute_in_a_branch_is_nobodys() =>
        Mutants("<a href=\"/x\">", Open("a") + "if (b) { " + Attribute("href", "\"/x\"") + "}").ShouldBe([Hide("a")]);

    [Theory]
    // In the file as the generator wrote it, with the space around it: the place of the tag. Else the place of the whole.
    [InlineData("x <b>y</b> <p>z</p>", "\"\\n  <b>y</b> <p>z</p> \"", "hide-element: @* hidden: <p> *@ (<p>@11) (0, \"<div style=\\\"display:none!important\\\">\\n  <b>y</b> <p>z</p> </div>\")")]
    [InlineData("x <p a='1'>z</p>", "\"<p a=\\\"1\\\">z</p>\"", "hide-element: @* an element is in the page but not visible *@ (<p@2) (0, \"<div style=\\\"display:none!important\\\"><p a=\\\"1\\\">z</p></div>\")")]
    public void Markup_is_changed_at_its_place(string razor, string markup, string expected) =>
        Mutants(razor, $"__builder.AddMarkupContent(0, {markup}); ").ShouldBe([expected]);

    [Fact]
    public void The_first_visible_element_of_markup_stands_for_all()
    {
        PageMutator.Edit[] edits = [.. PageMutator.EditsOf("x<b></b><p>1</p><td>2</td>")];

        edits.ShouldHaveSingleItem().Start.ShouldBe(8);
    }

    [Fact]
    public void A_role_is_lost_between_other_markup() =>
        PageMutator.EditsOf("x<i>y</i><h2 id=1>t</h2>z").Last().Markup.ShouldBe("x<i>y</i><div id=1>t</div>z");
}
