using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;
using MutateNet.CSharp.Razor;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// Every razorpages.* mutant of a page that uses each feature of Razor the mutators know, from the code the Razor source generator
/// really writes for it (Razor/Orders_cshtml.g.cs.txt), and of page handlers. They compile against the ASP.NET Core of the
/// SDK. RazorPagesSampleTests runs them on real pages.
/// </summary>
public sealed class RazorPagesMutantListTests
{
    private const string PagePath = "/app/Pages/Orders.cshtml";

    private const string CodeBehind = """
        using System.Collections.Generic;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.Mvc.RazorPages;
        using Microsoft.AspNetCore.Mvc.Rendering;
        using Microsoft.AspNetCore.Razor.TagHelpers;
        namespace App.Pages;
        public class OrdersModel : PageModel
        {
            public string Name { get; set; } = "n";
            public int Count { get; set; }
            public string? Message { get; set; }
            public string[] Items { get; } = ["a"];
            public List<SelectListItem> Kinds { get; } = [];
        }
        public class BadgeTagHelper : TagHelper { public int Level { get; set; } public string? Text { get; set; } }
        [HtmlTargetElement("note")] public class NoteTagHelper : TagHelper { public int Level { get; set; } public string? Text { get; set; } }
        [HtmlTargetElement("note")] public class SecondNoteTagHelper : TagHelper { public int Level { get; set; } public string? Text { get; set; } }
        """;

    /// <summary>The assemblies of ASP.NET Core and the extensions it uses, next to the runtime that runs this test.</summary>
    private static readonly Lazy<MetadataReference[]> s_aspNetCore = new(() =>
    {
        string runtime = Path.TrimEndingDirectorySeparator(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory());
        string shared = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(runtime))!, "Microsoft.AspNetCore.App");
        string version = Directory.EnumerateDirectories(shared, $"{Environment.Version.Major}.*").Order(StringComparer.Ordinal).Last();
        return [.. Directory.EnumerateFiles(version, "Microsoft.*.dll").Concat(Directory.EnumerateFiles(runtime, "Microsoft.Extensions.*.dll"))
            .Select(f => MetadataReference.CreateFromFile(f))];
    });

    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(RazorPagesMutantListTests).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static CSharpMutationResult Mutate(string page, MutationFilter filter, string generatedPath = "Razor/Pages/Orders_cshtml.g.cs") => TestCompiler.Mutate(
        TestCompiler.Compile([(CodeBehind, "Pages/Orders.cshtml.g.cs"), (Resource("Orders_cshtml.g.cs.txt"), generatedPath)], references: s_aspNetCore.Value),
        new CSharpMutationOptions { Filter = filter, ReadRazorFile = path => path == PagePath ? SourceText.From(page) : null });

    private static string[] Lines(CSharpMutationResult result, string page)
    {
        Assert.Empty(result.UnresolvedErrors);
        Assert.All(result.Mutants, m => Assert.Equal(PagePath, m.FilePath));
        Assert.All(result.Mutants, m => Assert.Equal(m.OriginalText, page.Substring(m.Location.SpanStart, m.Location.SpanLength)));
        Assert.Equal(result.Mutants.Count, result.Mutants.Select(m => m.Key).Distinct().Count());
        return [.. result.Mutants.Where(m => m.MutatorId.StartsWith("razorpages.", StringComparison.Ordinal))
            .Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}{(m.Status == MutantStatus.Ignored ? " [off]" : "")}")];
    }

    [Fact]
    public void Every_mutant_of_a_page()
    {
        string page = Resource("Orders.cshtml.txt");
        const string expected = """
            8 razorpages.remove-static-attribute: class="title" => @* removed *@
            8 razorpages.remove-static-attribute: data-x='one' => @* removed *@
            8 razorpages.remove-text: Orders &amp; more => @* removed *@
            10 razorpages.remove-attribute: title="@Model.Name" => @* removed *@
            10 razorpages.remove-attribute: class="wide @(Model.Count > 3 ? "big" : "small") end" => @* removed *@
            10 razorpages.remove-attribute: hidden="@(Model.Count == 0)" => @* removed *@
            10 razorpages.remove-output: @Model.Count => @* removed *@
            10 razorpages.remove-text: of => @* removed *@
            10 razorpages.remove-output: @(Model.Count + 1) => @* removed *@
            10 razorpages.remove-text: : => @* removed *@
            10 razorpages.remove-output: @Model.Name => @* removed *@
            10 razorpages.skip-encoding: @Model.Name => @Html.Raw(Model.Name)
            13 razorpages.remove-static-attribute: class="alert" => @* removed *@
            13 razorpages.remove-static-attribute: role="status" => @* removed *@
            13 razorpages.remove-output: @Model.Message => @* removed *@
            13 razorpages.skip-encoding: @Model.Message => @Html.Raw(Model.Message)
            16 razorpages.skip-tag-helper: <div => @* <div without its tag helper *@
            16 razorpages.remove-static-attribute: class="text-danger" => @* removed *@
            17 razorpages.skip-tag-helper: <label => @* <label without its tag helper *@
            18 razorpages.skip-tag-helper: <input => @* <input without its tag helper *@
            18 razorpages.remove-static-attribute: class="form-control" => @* removed *@
            18 razorpages.remove-attribute: disabled="@(Model.Count > 9)" => @* removed *@
            19 razorpages.skip-tag-helper: <span => @* <span without its tag helper *@
            19 razorpages.remove-static-attribute: class="text-danger" => @* removed *@
            20 razorpages.remove-text: None => @* removed *@
            20 razorpages.skip-tag-helper: <select => @* <select without its tag helper *@
            20 razorpages.remove-tag-helper-attribute: asp-items="Model.Kinds" => @* removed *@
            21 razorpages.remove-static-attribute: type="submit" => @* removed *@
            21 razorpages.remove-static-attribute: disabled => @* removed *@
            21 razorpages.remove-text: Save => @* removed *@
            15 razorpages.skip-tag-helper: <form => @* <form without its tag helper *@
            15 razorpages.remove-tag-helper-attribute: asp-page-handler="Save" => @* removed *@
            15 razorpages.remove-tag-helper-attribute: asp-route-id="@Model.Count" => @* removed *@
            26 razorpages.remove-tag-helper-attribute: model="item" => @* removed *@
            26 razorpages.remove-partial: <partial => @* removed *@
            27 razorpages.remove-output: @item => @* removed *@
            27 razorpages.skip-encoding: @item => @Html.Raw(item)
            27 razorpages.remove-text: x => @* removed *@
            27 razorpages.skip-tag-helper: <a => @* <a without its tag helper *@
            27 razorpages.remove-tag-helper-attribute: asp-page="Orders" => @* removed *@
            27 razorpages.remove-tag-helper-attribute: asp-route-id="@local" => @* removed *@
            27 razorpages.remove-attribute: title="Go @item" => @* removed *@
            30 razorpages.remove-partial: @await Html.PartialAsync("_Row", "z") => @* removed *@
            31 razorpages.remove-output: @Html.Raw("<hr>") => @* removed *@
            31 razorpages.encode-raw: @Html.Raw("<hr>") => @("<hr>")
            32 razorpages.remove-output: @Html.DisplayFor(m => m.Name) => @* removed *@
            33 razorpages.remove-output: @Total(3) => @* removed *@
            33 razorpages.skip-encoding: @Total(3) => @Html.Raw(Total(3))
            34 razorpages.skip-tag-helper: <badge => @* <badge without its tag helper *@
            34 razorpages.remove-tag-helper-attribute: level="local * 2" => @* removed *@
            34 razorpages.remove-tag-helper-attribute: text="Hi @Model.Name" => @* removed *@
            35 razorpages.remove-tag-helper-attribute: size="4" => @* removed *@
            35 razorpages.remove-partial: <vc:cart => @* removed *@
            36 razorpages.remove-partial: @await Component.InvokeAsync("Cart", new { size = 5 }) => @* removed *@
            37 razorpages.remove-text: dev => @* removed *@
            37 razorpages.skip-tag-helper: <environment => @* <environment without its tag helper *@
            38 razorpages.skip-tag-helper: <img => @* <img without its tag helper *@
            38 razorpages.remove-tag-helper-attribute: asp-append-version="true" => @* removed *@
            38 razorpages.remove-static-attribute: alt="logo" => @* removed *@
            41 razorpages.remove-output: @Env.EnvironmentName => @* removed *@ [off]
            41 razorpages.skip-encoding: @Env.EnvironmentName => @Html.Raw(Env.EnvironmentName) [off]
            42 razorpages.remove-section: @section Scripts => @* removed *@
            43 razorpages.remove-static-attribute: src="~/x.js" => @* removed *@
            44 razorpages.remove-output: @Model.Count => @* removed *@
            48 razorpages.remove-output: @Model.Count => @* removed *@
            48 razorpages.remove-static-attribute: id=plain => @* removed *@
            48 razorpages.remove-text: me => @* removed *@
            48 razorpages.remove-text: @example.com => @* removed *@
            49 razorpages.remove-attribute: lang=@Model.Name => @* removed *@
            49 razorpages.remove-attribute: class="@if (Model.Count > 1) { <text>many</text> }" => @* removed *@
            49 razorpages.remove-text: é => @* removed *@
            53 razorpages.remove-text: One => @* removed *@
            56 razorpages.remove-output: @Model.Count.ToString("N") => @* removed *@
            56 razorpages.skip-encoding: @Model.Count.ToString("N") => @Html.Raw(Model.Count.ToString("N"))
            60 razorpages.skip-tag-helper: <note => @* <note without its tag helper *@
            60 razorpages.remove-tag-helper-attribute: level="7" => @* removed *@
            60 razorpages.remove-tag-helper-attribute: text="@Model.Name" => @* removed *@
            61 razorpages.remove-output: @parsed => @* removed *@
            64 razorpages.remove-output: @s => @* removed *@
            64 razorpages.skip-encoding: @s => @Html.Raw(s)
            """;

        CSharpMutationResult result = Mutate(page, new MutationFilter { IncludeMutators = ["razorpages.*"] });

        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', Lines(result, page)));
    }

    [Fact]
    public void The_CSharp_of_a_page_gets_the_other_mutators()
    {
        string page = Resource("Orders.cshtml.txt");
        CSharpMutationResult result = Mutate(page, MutationFilter.All);
        string[] lines = [.. result.Mutants.Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}")];

        Assert.Contains("6 arith.plus-to-minus: Model.Count + 5 => Model.Count - 5", lines);
        Assert.Contains("10 string.to-empty: \"big\" => \"\"", lines);
        Assert.Contains("11 conditional.to-false: Model.Message is not null => false", lines);
        Assert.Contains("15 bool.true-to-false: true => false", lines);
        Assert.DoesNotContain(result.Mutants, m => m.MutatorId.StartsWith("blazor.", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Mutants, m => m.OriginalText.Contains("__", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_that_changed_since_the_build_has_no_mutants_at_a_wrong_place()
    {
        const string page = "@page\n<p>Something else</p>\n";
        Lines(Mutate(page, new MutationFilter { IncludeMutators = ["razorpages.*"] }), page).ShouldBeEmpty();

        // It ends inside a tag.
        string whole = Resource("Orders.cshtml.txt");
        string half = whole[..(whole.IndexOf("asp-page-handler", StringComparison.Ordinal) - 1)];
        Lines(Mutate(half, new MutationFilter { IncludeMutators = ["razorpages.*"] }), half).ShouldNotContain(l => l.Contains("asp-", StringComparison.Ordinal));
    }

    [Fact]
    public void A_mutant_of_several_statements_takes_all_of_them_out()
    {
        string page = Resource("Orders.cshtml.txt");
        CSharpMutationResult result = Mutate(page, new MutationFilter { IncludeMutators = ["razorpages.*"] });
        string placed = result.Compilation.SyntaxTrees.Single(t => t.FilePath.EndsWith("_cshtml.g.cs", StringComparison.Ordinal)).ToString();
        int Switches(string original) =>
            System.Text.RegularExpressions.Regex.Count(placed, $@"\bIs\({result.Mutants.Single(m => m.OriginalText == original).Id}\)");

        Assert.Equal(5, Switches("class=\"wide @(Model.Count > 3 ? \"big\" : \"small\") end\"")); // begin, three values, end
        Assert.Equal(3, Switches("level=\"7\"")); // both tag helpers of <note>, and the attribute itself
        Assert.Equal(2, Switches("<note"));
        Assert.Equal(1, Switches("<vc:cart"));
    }

    [Theory]
    [InlineData("a <b>c</b>\n", "a|c")]
    [InlineData("<p class=\"x y\" id='i' lang=en hidden>t", "class=\"x y\"|id='i'|lang=en|hidden|t")]
    [InlineData("<br/><img alt=\"a > b\"/>", "alt=\"a > b\"")]
    [InlineData("1 < 2 <p>3", "1 < 2|3")]
    [InlineData("<!DOCTYPE html><!-- <b>no</b> -->yes", "yes")]
    [InlineData("<script defer>if (a < b) { '</p>' }</script>x<style>p { }</STYLE>y", "defer|x|y")]
    // In pieces, as C# in the middle leaves them.
    [InlineData("<p data-id=\"¦\" id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p data-id='a¦b' id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p data-id=¦ id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p¦ id=\"i\">t¦</p>u", "id=\"i\"|t|u")]
    [InlineData("<!-- a¦ b --> c", "c")]
    [InlineData("<script>a = ¦;</script>b", "b")]
    [InlineData("<p data-id=\"a¦b¦c\" id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p data-id=¦\"a\" id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p data-id=¦'a>' id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<p data-id=\"¦b c d¦\" id=\"i\">t", "id=\"i\"|t")]
    [InlineData("<!-- a¦--> c", "c")]
    [InlineData("<script/>a < b</script>c", "c")]
    [InlineData("<script/x>a < b</script>c", "c")]
    [InlineData("<script>x</scrip>y z</script>b", "b")]
    [InlineData("a <¦b", "a <|b")]
    [InlineData("<p id=x¦ b=1>t", "id=x|b=1|t")]
    [InlineData("<b x></b><!DOCTYPE html>y", "x|y")]
    [InlineData("<!DOCTYPE¦ html>y", "html|y")]
    [InlineData("a a b a", "a a b a")]
    [InlineData("  a  <b>  c", "a|c")]
    public void Text_and_plain_attributes_are_found(string pieces, string expected)
    {
        var state = new HtmlState();
        string.Join('|', pieces.Split('¦').SelectMany(piece => state.Read(piece).Select(p => piece.Substring(p.Start, p.Length)))).ShouldBe(expected);
    }

    [Fact]
    public void Globs_and_a_missing_file_leave_the_page_out()
    {
        string page = Resource("Orders.cshtml.txt");
        Assert.NotEmpty(Mutate(page, new MutationFilter { IncludeFiles = ["**/*.cshtml"] }).Mutants);
        Assert.Empty(Mutate(page, new MutationFilter { ExcludeFiles = ["**/*.cshtml"] }).Mutants);
        Assert.Empty(Mutate(page, new MutationFilter(), "Razor/Pages/Orders_razor.g.cs").Mutants);
    }

    [Fact]
    public void Every_mutant_of_page_handlers()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using Microsoft.AspNetCore.Mvc.RazorPages;
            public class EditModel : PageModel
            {
                public IActionResult OnGet(int id) => id < 0 ? NotFound() : Page();
                public async Task<IActionResult> OnPostAsync(int id, string url)
                {
                    await Task.Yield();
                    if (id == 1) { return this.RedirectToPage("Index", new { id }); }
                    if (id == 2) { return RedirectToPage("Index", "Saved", routeValues: new { id }, fragment: "f"); }
                    if (id == 3) { return RedirectToPage("Index", null); }
                    if (id == 4) { return LocalRedirect(url); }
                    if (id == 5) { return Forbid(); }
                    if (id == 6) { return Content("x"); }
                    return base.BadRequest(id);
                }
                public RedirectToPageResult OnPostNext(int id) => RedirectToPage("Next", new { id });
                public PageResult Same() => Page();
                public object Other(Pager pager) => pager.Page();
                public IActionResult Answer() => new Pager().NotFound();
                public IActionResult OnGetBack(int id) => RedirectToPage(routeValues: new { id }, pageName: "Back");
                public IActionResult OnGetMine() => new Mine.PageModel().NotFound();
            }
            public class Pager { public IActionResult Page() => null!; public IActionResult NotFound() => null!; public IActionResult Show() => Page(); }
            public class HomeController : Controller { public IActionResult Index() => NotFound(); }
            public class Own : Mine.PageModel { public IActionResult OnGet() => NotFound(); }
            namespace Mine { public class PageModel { public Microsoft.AspNetCore.Mvc.IActionResult NotFound() => null!; } }
            """;
        const string expected = """
            6 razorpages.page-instead-of-error: NotFound() => Page()
            6 razorpages.redirect-instead-of-page: Page() => RedirectToPage()
            10 razorpages.skip-redirect: this.RedirectToPage("Index", new { id }) => Page()
            10 razorpages.remove-route-values: new { id } => (object)null!
            11 razorpages.skip-redirect: RedirectToPage("Index", "Saved", routeValues: new { id }, fragment: "f") => Page()
            11 razorpages.remove-route-values: new { id } => (object)null!
            12 razorpages.skip-redirect: RedirectToPage("Index", null) => Page()
            13 razorpages.skip-redirect: LocalRedirect(url) => Page()
            14 razorpages.page-instead-of-error: Forbid() => Page()
            16 razorpages.page-instead-of-error: base.BadRequest(id) => Page()
            18 razorpages.remove-route-values: new { id } => (object)null!
            22 razorpages.skip-redirect: RedirectToPage(routeValues: new { id }, pageName: "Back") => Page()
            22 razorpages.remove-route-values: new { id } => (object)null!
            """;

        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile([(source, "Edit.cs")], references: s_aspNetCore.Value), new CSharpMutationOptions { Filter = MutationFilter.All });

        Assert.Multiple(
            () => result.UnresolvedErrors.ShouldBeEmpty(),
            () => string.Join('\n', result.Mutants
                .Where(m => m.MutatorId.StartsWith("razorpages.", StringComparison.Ordinal)).Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}")).ShouldBe(expected.ReplaceLineEndings("\n")));
    }

    [Fact]
    public void The_answers_of_pages_that_Playwright_sees()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using Microsoft.AspNetCore.Mvc.RazorPages;
            public class EditModel : PageModel { public IActionResult OnGet(string url) => url == "" ? NotFound() : Redirect(url); }
            public class View : Page { public override Task ExecuteAsync() => Task.CompletedTask; public IActionResult Answer() => NotFound(); }
            public class Mine : Other.PageModel { public IActionResult Answer() => NotFound(); }
            namespace Other { public class PageModel { public IActionResult NotFound() => null!; } }
            """;

        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile([(source, "Edit.cs")], references: s_aspNetCore.Value), new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = ["playwright.*"] } });

        Assert.Multiple(
            () => result.UnresolvedErrors.ShouldBeEmpty(),
            () => result.Mutants.Where(m => m.MutatorId.StartsWith("playwright.", StringComparison.Ordinal)).Select(m => $"{m.Location.StartLine} {m.MutatorId} {m.OriginalText}")
                .ShouldBe(["4 playwright.server.hide-error NotFound()", "4 playwright.server.redirect-home url", "5 playwright.server.hide-error NotFound()"]));
    }

    /// <summary>Most parts are only left out; what runs instead of the others is here.</summary>
    [Fact]
    public void What_runs_instead_of_a_part_of_a_page()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CSharpMutationResult result = Mutate(Resource("Orders.cshtml.txt"), new MutationFilter { IncludeMutators = ["razorpages.*"] });
        ILookup<string, string> branches = result.Compilation.SyntaxTrees.SelectMany(t => t.GetRoot(token).GetAnnotatedNodes(Placement.MutantPlacer.BranchAnnotationKind))
            .ToLookup(n => n.GetAnnotations(Placement.MutantPlacer.BranchAnnotationKind).Single().Data!, n => string.Join(' ', n.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

        string.Join('\n', result.Mutants.Where(m => m.Status == MutantStatus.Pending && m.MutatorId.StartsWith("razorpages.", StringComparison.Ordinal)).Select(m => $"{m.MutatorId}: {branches[$"{m.Id}"].First()}").Distinct().Order(StringComparer.Ordinal)).ShouldBe(
            """
            razorpages.encode-raw: {Write("<hr>" #line default #line hidden #nullable disable );}
            razorpages.remove-attribute: {}
            razorpages.remove-output: {}
            razorpages.remove-partial: {}
            razorpages.remove-section: {}
            razorpages.remove-static-attribute: {WriteLiteral(" <div class=\"alert\">");}
            razorpages.remove-static-attribute: {WriteLiteral(" <div role=\"status\">");}
            razorpages.remove-static-attribute: {WriteLiteral("<h1 class=\"title\">Orders &amp; more</h1>\n\n<p");}
            razorpages.remove-static-attribute: {WriteLiteral("<h1 data-x='one'>Orders &amp; more</h1>\n\n<p");}
            razorpages.remove-static-attribute: {WriteLiteral("\">me");}
            razorpages.remove-static-attribute: {WriteLiteral("\n <button disabled>Save</button>\n");}
            razorpages.remove-static-attribute: {WriteLiteral("\n <button type=\"submit\">Save</button>\n");}
            razorpages.remove-static-attribute: {}
            razorpages.remove-tag-helper-attribute: {}
            razorpages.remove-text: {WriteLiteral(" ");}
            razorpages.remove-text: {WriteLiteral(" <b></b>");}
            razorpages.remove-text: {WriteLiteral(" <i></i>\n");}
            razorpages.remove-text: {WriteLiteral("");}
            razorpages.remove-text: {WriteLiteral("</p>\n<p");}
            razorpages.remove-text: {WriteLiteral("<h1 class=\"title\" data-x='one'></h1>\n\n<p");}
            razorpages.remove-text: {WriteLiteral("<i></i>");}
            razorpages.remove-text: {WriteLiteral("></p>\n");}
            razorpages.remove-text: {WriteLiteral("\" id=plain>");}
            razorpages.remove-text: {WriteLiteral("\n <button type=\"submit\" disabled></button>\n");}
            razorpages.skip-encoding: {WriteLiteral(Model.Count.ToString("N") #line default #line hidden #nullable disable );}
            razorpages.skip-encoding: {WriteLiteral(Model.Message #line default #line hidden #nullable disable );}
            razorpages.skip-encoding: {WriteLiteral(Model.Name #line default #line hidden #nullable disable );}
            razorpages.skip-encoding: {WriteLiteral(Total(3) #line default #line hidden #nullable disable );}
            razorpages.skip-encoding: {WriteLiteral(item #line default #line hidden #nullable disable );}
            razorpages.skip-encoding: {WriteLiteral(s #line default #line hidden #nullable disable );}
            razorpages.skip-tag-helper: {}
            """);
    }
}
