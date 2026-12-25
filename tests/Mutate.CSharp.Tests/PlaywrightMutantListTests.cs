using MutateNet.CSharp.Mutators.Playwright;

namespace MutateNet.CSharp.Tests;

/// <summary>What the playwright.* mutators make of every form they handle, and of the forms they leave alone.</summary>
public sealed class PlaywrightMutantListTests
{
    [Fact]
    public void Code_that_uses_Playwright() => MutantList.Check(
        """
        using System;
        using System.Threading.Tasks;
        using Microsoft.Playwright;
        namespace Microsoft.Playwright
        {
            public class LocatorCheckOptions;
            public class LocatorFilterOptions;
            public interface ILocator
            {
                ILocator First { get; }
                ILocator Last { get; }
                ILocator Filter(LocatorFilterOptions? options = null);
                ILocator And(ILocator other);
                ILocator Or(ILocator other);
                Task ClickAsync();
                Task CheckAsync(LocatorCheckOptions? options = null);
                Task UncheckAsync();
                Task<bool> IsVisibleAsync();
                Task<bool> IsHiddenAsync();
                Task<bool> IsEnabledAsync();
                Task<bool> IsDisabledAsync();
            }
            public interface ILocatorAssertions { ILocatorAssertions Not { get; } Task ToBeVisibleAsync(); Task ToHaveCountAsync(int count); }
        }
        public class Other { public int First => 1; public int Last => 2; public Task ClickAsync() => Task.CompletedTask; public Task ToBeAsync() => Task.CompletedTask; public Other Filter() => this; }
        public class Page(ILocator row, Other other)
        {
            private static ILocatorAssertions Expect(ILocator locator) => throw new Exception();
            public Task Click() => row.ClickAsync();
            public async Task Statement() { await row.ClickAsync(); }
            public Task Check() => row.CheckAsync();
            public Task Uncheck() => row.UncheckAsync();
            public Task CheckWith(LocatorCheckOptions options) => row.CheckAsync(options);
            public Task Shown() => Expect(row).ToBeVisibleAsync();
            public async Task Gone() { await Expect(row).Not.ToHaveCountAsync(2); }
            public async Task<bool> State() => await row.IsVisibleAsync() || await row.IsHiddenAsync() || await row.IsEnabledAsync() || await row.IsDisabledAsync();
            public ILocator Find() => row.Filter(new()).First.And(row).Or(row.Last);
            public Func<Task> Later() => () => row.ClickAsync();
            public int NotPlaywright() { _ = other.ClickAsync(); _ = other.ToBeAsync(); return other.Filter().First + other.Last; }
        }
        """,
        ["playwright."],
        [],
        """
        playwright.api.skip-action: row.ClickAsync() => global::System.Threading.Tasks.Task.CompletedTask
        playwright.api.opposite-action: row.CheckAsync() => row.UncheckAsync()
        playwright.api.skip-action: row.CheckAsync() => global::System.Threading.Tasks.Task.CompletedTask
        playwright.api.opposite-action: row.UncheckAsync() => row.CheckAsync()
        playwright.api.skip-action: row.UncheckAsync() => global::System.Threading.Tasks.Task.CompletedTask
        playwright.api.skip-action: row.CheckAsync(options) => global::System.Threading.Tasks.Task.CompletedTask
        playwright.api.negate-assertion: Expect(row).ToBeVisibleAsync() => Expect(row).Not.ToBeVisibleAsync()
        playwright.api.negate-assertion: Expect(row).Not.ToHaveCountAsync(2) => Expect(row).ToHaveCountAsync(2)
        playwright.api.opposite-state: row.IsVisibleAsync() => row.IsHiddenAsync()
        playwright.api.opposite-state: row.IsHiddenAsync() => row.IsVisibleAsync()
        playwright.api.opposite-state: row.IsEnabledAsync() => row.IsDisabledAsync()
        playwright.api.opposite-state: row.IsDisabledAsync() => row.IsEnabledAsync()
        playwright.api.drop-filter: row.Filter(new()).First.And(row).Or(row.Last) => row.Filter(new()).First.And(row)
        playwright.api.drop-filter: row.Filter(new()).First.And(row) => row.Filter(new()).First
        playwright.api.other-element: row.Filter(new()).First => row.Filter(new()).Last
        playwright.api.drop-filter: row.Filter(new()) => row
        playwright.api.other-element: row.Last => row.First
        playwright.api.skip-action: row.ClickAsync() => global::System.Threading.Tasks.Task.CompletedTask
        """);

    private static string[] Mutants(string source) =>
        [.. MutantList.Of(TestCompiler.Mutate(TestCompiler.Compile(source), new CSharpMutationOptions { Filter = new() { IncludeMutators = ["playwright.*"] } }), "playwright.")];

    [Theory]
    [InlineData("BlurAsync")]
    [InlineData("CheckAsync")]
    [InlineData("ClearAsync")]
    [InlineData("ClickAsync")]
    [InlineData("DblClickAsync")]
    [InlineData("DispatchEventAsync")]
    [InlineData("DownAsync")]
    [InlineData("DragAndDropAsync")]
    [InlineData("DragToAsync")]
    [InlineData("FillAsync")]
    [InlineData("FocusAsync")]
    [InlineData("HoverAsync")]
    [InlineData("InsertTextAsync")]
    [InlineData("MoveAsync")]
    [InlineData("PressAsync")]
    [InlineData("PressSequentiallyAsync")]
    [InlineData("ScrollIntoViewIfNeededAsync")]
    [InlineData("SelectTextAsync")]
    [InlineData("SetCheckedAsync")]
    [InlineData("SetInputFilesAsync")]
    [InlineData("TapAsync")]
    [InlineData("TypeAsync")]
    [InlineData("UncheckAsync")]
    [InlineData("UpAsync")]
    [InlineData("WheelAsync")]
    public void Every_action_is_skipped_when_its_task_is_passed_on(string action)
    {
        string Source(string result, string @namespace) =>
            $"namespace {@namespace} {{ public interface IPage {{ System.Threading.Tasks.{result} {action}(); }} }} class T(global::{@namespace}.IPage p) {{ System.Threading.Tasks.Task M() => p.{action}(); }}";
        string expected = $"playwright.api.skip-action: p.{action}() => global::System.Threading.Tasks.Task.CompletedTask";

        Assert.Multiple(
            () => Mutants(Source("Task", "Microsoft.Playwright")).ShouldContain(expected),
            () => Mutants(Source("Task<int>", "Microsoft.Playwright")).ShouldNotContain(expected),
            () => Mutants(Source("Task", "Other")).ShouldBeEmpty());
    }

    /// <summary>Methods and properties of Playwright that have the name of something they are not.</summary>
    [Fact]
    public void Look_alikes_of_Playwright() => MutantList.Check(
        """
        using System.Threading.Tasks;
        using Microsoft.Playwright;
        namespace Microsoft.Playwright
        {
            public interface IPages { int First { get; } Task ToFrontAsync(); Task CheckAsync(int times); Task UncheckAsync(int times); Task IsHiddenAsync(); Task IsVisibleAsync(); }
            public interface IPageAssertions { IPageAssertions Not { get; } Task ToBe(); Task OrBeAsync(); }
        }
        class T(IPages pages, IPageAssertions assertions)
        {
            int First() => pages.First;
            Task Front() => pages.ToFrontAsync();
            Task Named() => assertions.ToBe();
            Task Or() => assertions.OrBeAsync();
            Task Times() => pages.CheckAsync(2);
            Task State() => pages.IsHiddenAsync();
        }
        """,
        ["playwright."],
        ["playwright.*"],
        """
        playwright.api.opposite-action: pages.CheckAsync(2) => pages.UncheckAsync(2)
        playwright.api.skip-action: pages.CheckAsync(2) => global::System.Threading.Tasks.Task.CompletedTask
        playwright.api.opposite-state: pages.IsHiddenAsync() => pages.IsVisibleAsync()
        """);

    private const string AspNet = """
        namespace Microsoft.AspNetCore.Http
        {
            public interface IResult;
            public static class Results
            {
                public static IResult Ok(object? value = null) => null!;
                public static IResult Json(object? value) => null!;
                public static IResult NotFound() => null!;
                public static IResult StatusCode(int code) => null!;
                public static IResult Redirect(string url, bool permanent = false) => null!;
            }
            public class HttpResponse { public void Redirect(string location) { } }
        }
        namespace Microsoft.AspNetCore.Components { public class NavigationManager { public void NavigateTo(string uri, bool forceLoad = false) { } } }
        namespace Microsoft.AspNetCore.Builder
        {
            public class Endpoint { public Endpoint WithName(string name) => this; }
            public static class AuthorizationEndpointConventionBuilderExtensions { public static T RequireAuthorization<T>(this T builder) => builder; }
        }
        namespace Microsoft.AspNetCore.Mvc
        {
            public interface IActionResult;
            public abstract class ActionResult : IActionResult;
            public class ActionResult<T> { public static implicit operator ActionResult<T>(ActionResult result) => new(); public static implicit operator ActionResult<T>(T value) => new(); }
            public class StatusCodeResult(int code) : ActionResult { public int Code => code; }
            public class NotFoundResult() : StatusCodeResult(404);
            public class OkObjectResult(object? value) : ActionResult { public object? Value => value; }
            public class ViewResult : ActionResult;
            public class RedirectResult : ActionResult;
            public abstract class ControllerBase
            {
                public OkObjectResult Ok(object? value) => new(value);
                public NotFoundResult NotFound() => new();
                public RedirectResult Redirect(string url) => new();
            }
            public abstract class Controller : ControllerBase { public ViewResult View() => new(); }
        }
        """;

    [Fact]
    public void What_an_app_answers() => MutantList.Check(
        """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Components;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Mvc;
        """ + "\n" + AspNet + "\n" + """
        public class Orders : Controller
        {
            public IActionResult Index() => View();
            public ActionResult Find(int id) { return id > 1 ? Ok(id) : NotFound(); }
            public async Task<ActionResult<string>> Name(int id) { await Task.Yield(); return id switch { 1 => Ok("a"), _ => (NotFound()) }; }
            public ViewResult Exact() => View();
            public string Text() { ViewResult view = View(); return view + ""; }
            public IActionResult Go(string url) => Redirect(url);
            private string Ok(string text) => text;
        }
        public static class Api
        {
            public static IResult Get(int id) => id > 1 ? Results.Ok(id) : Results.NotFound();
            public static IResult Send(string url) => Results.Redirect(url);
            public static void Navigate(NavigationManager navigation, HttpResponse response, string url)
            {
                navigation.NavigateTo(url);
                navigation.NavigateTo("/x");
                navigation.NavigateTo($"/x/{url}", true);
                response.Redirect(url + "/");
            }
            public static void Map(Endpoint endpoint)
            {
                endpoint.WithName("x").RequireAuthorization();
                endpoint.RequireAuthorization();
                endpoint.RequireAuthorization().WithName("y");
            }
        }
        """,
        ["playwright."],
        ["playwright.*"],
        """
        playwright.server.fail-response: View() => (global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(500)
        playwright.server.fail-response: Ok(id) => (global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(500)
        playwright.server.hide-error: NotFound() => (global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(200)
        playwright.server.hide-error: NotFound() => (global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(200)
        playwright.server.redirect-home: url => "/"
        playwright.server.fail-response: Results.Ok(id) => global::Microsoft.AspNetCore.Http.Results.StatusCode(500)
        playwright.server.hide-error: Results.NotFound() => global::Microsoft.AspNetCore.Http.Results.Ok()
        playwright.server.redirect-home: url => "/"
        playwright.server.redirect-home: url => "/"
        playwright.server.redirect-home: url + "/" => "/"
        playwright.server.allow-anonymous: endpoint.WithName("x").RequireAuthorization() => endpoint.WithName("x")
        playwright.server.allow-anonymous: endpoint.RequireAuthorization() => endpoint
        """);

    /// <summary>Every answer by its name, from minimal APIs and from each class of MVC that has it.</summary>
    [Theory]
    [InlineData("Accepted", true)]
    [InlineData("Content", true)]
    [InlineData("Created", true)]
    [InlineData("File", true)]
    [InlineData("Json", true)]
    [InlineData("NoContent", true)]
    [InlineData("Ok", true)]
    [InlineData("Page", true)]
    [InlineData("PartialView", true)]
    [InlineData("Stream", true)]
    [InlineData("Text", true)]
    [InlineData("View", true)]
    [InlineData("BadRequest", false)]
    [InlineData("Conflict", false)]
    [InlineData("Forbid", false)]
    [InlineData("InternalServerError", false)]
    [InlineData("NotFound", false)]
    [InlineData("Problem", false)]
    [InlineData("Unauthorized", false)]
    [InlineData("UnprocessableEntity", false)]
    [InlineData("ValidationProblem", false)]
    [InlineData("StatusCode", null)]
    public void Every_answer(string name, bool? success)
    {
        const string http = "Microsoft.AspNetCore.Http", mvc = "Microsoft.AspNetCore.Mvc", pages = mvc + ".RazorPages";
        string Minimal(string @namespace, string type) =>
            $"namespace Microsoft.AspNetCore.Http {{ public interface IResult; }} namespace {@namespace} {{ public static class {type} {{ public static {http}.IResult {name}() => null!; }} }} "
            + $"class T {{ {http}.IResult M() => global::{@namespace}.{type}.{name}(); }}";
        string Mvc(string @namespace, string type) =>
            $"namespace {mvc} {{ public interface IActionResult; public class ActionResult : IActionResult; }} namespace {@namespace} {{ public class {type} {{ protected {mvc}.ActionResult {name}() => new(); }} }} "
            + $"class T : global::{@namespace}.{type} {{ {mvc}.IActionResult M() => {name}(); }}";
        string id = success == true ? "playwright.server.fail-response: " : "playwright.server.hide-error: ";
        bool Found(string source) => Mutants(source).Any(m => m.StartsWith(id, StringComparison.Ordinal));

        Assert.Multiple(
            () => Found(Minimal(http, "Results")).ShouldBe(success is not null),
            () => Found(Mvc(mvc, "ControllerBase")).ShouldBe(success is not null),
            () => Found(Mvc(mvc, "Controller")).ShouldBe(success is not null),
            () => Found(Mvc(pages, "PageModel")).ShouldBe(success is not null),
            () => Found(Mvc(pages, "PageBase")).ShouldBe(success is not null),
            () => Found(Minimal(http, "Others")).ShouldBeFalse(),
            () => Found(Minimal("Others", "Results")).ShouldBeFalse(),
            () => Found(Mvc(mvc, "PageModel")).ShouldBeFalse(),
            () => Found(Mvc("Others", "PageModel")).ShouldBeFalse());
    }

    /// <summary>What decides which answer it is, is not an answer.</summary>
    [Fact]
    public void What_a_switch_looks_at_is_not_an_answer() => MutantList.Check(
        AspNet + "\n" + """
        public class Orders : Microsoft.AspNetCore.Mvc.Controller
        {
            public Microsoft.AspNetCore.Mvc.IActionResult Get() => View() switch { { } view => view, _ => NotFound() };
        }
        """,
        ["playwright."],
        ["playwright.*"],
        "playwright.server.hide-error: NotFound() => (global::Microsoft.AspNetCore.Mvc.ActionResult)new global::Microsoft.AspNetCore.Mvc.StatusCodeResult(200)");

    [Fact]
    public void Server_and_page_mutators_wait_for_Playwright_tests() => MutantList.Check(
        "using Microsoft.AspNetCore.Http;\n" + AspNet + "\npublic static class Api { public static IResult Get() => Results.Ok(); }",
        ["playwright."],
        [],
        "");

    [Theory]
    [InlineData("<h1>Orders</h1>", """
        page.hide-element <h1>: <div style="display:none!important"><h1>Orders</h1></div>
        page.lose-role <h1: <div>Orders</div>
        """)]
    [InlineData("""<button type="submit" title='Go'>Go</button>""", """
        page.hide-element <button type="submit" title='Go'>: <div style="display:none!important"><button type="submit" title='Go'>Go</button></div>
        page.disable-control <button: <button disabled type="submit" title='Go'>Go</button>
        page.lose-role <button: <span type="submit" title='Go'>Go</span>
        page.change-label title='Go': <button type="submit" title="mutated">Go</button>
        """)]
    [InlineData("""<a href="/a?b=c>d">A</a>""", """
        page.hide-element <a href="/a?b=c>d">: <div style="display:none!important"><a href="/a?b=c>d">A</a></div>
        page.break-link href="/a?b=c>d": <a href="javascript:void(0)">A</a>
        """)]
    [InlineData("""<div role="note"><hr></div>""", """page.change-label role="note": <div role="mutated"><hr></div>""")]
    [InlineData("""<input disabled><input type="hidden" name="t">""", """page.hide-element <input disabled>: <div style="display:none!important"><input disabled><input type="hidden" name="t"></div>""")]
    [InlineData("""<h2 role="tab">x</h2>""", """
        page.hide-element <h2 role="tab">: <div style="display:none!important"><h2 role="tab">x</h2></div>
        page.change-label role="tab": <h2 role="mutated">x</h2>
        """)]
    [InlineData("""<link href="a.css"><a href="#top"></a><!-- <button> --><script>"<p>"</script>""", """page.hide-element <a href="#top">: <div style="display:none!important"><link href="a.css"><a href="#top"></a><!-- <button> --><script>"<p>"</script></div>""")]
    [InlineData("""<link href="a.css"><script>"<p title='x'>"</script>""", "")]
    [InlineData("just text title=\"x\"", "")]
    [InlineData("<button>", """
        page.hide-element <button>: <div style="display:none!important"><button></div>
        page.disable-control <button: <button disabled>
        """)]
    public void Markup_without_CSharp(string markup, string expected) =>
        Assert.Equal(
            expected.ReplaceLineEndings("\n"),
            string.Join('\n', PageMutator.EditsOf(markup).Select(e => $"{e.Descriptor.Id["playwright.".Length..]} {markup.Substring(e.Start, e.Length)}: {e.Markup}")));
}
