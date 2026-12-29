using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using MutateNet.Core;

namespace MutateNet.CSharp.Tests;

/// <summary>
/// Every mutant of a component that uses each feature of Razor the blazor.* mutators know, from the code the Razor source
/// generator really writes for it (Razor/Orders_razor*.g.cs.txt), against stand-ins for the Blazor types that code calls.
/// </summary>
public sealed class RazorMutantListTests
{
    private const string Blazor = """
        namespace Microsoft.AspNetCore.Components
        {
            using System;
            using System.Globalization;
            using System.Threading.Tasks;
            public delegate void RenderFragment(Rendering.RenderTreeBuilder builder);
            public delegate RenderFragment RenderFragment<T>(T value);
            public sealed class ParameterAttribute : Attribute;
            public sealed class RouteAttribute(string template) : Attribute { public string Template => template; }
            public struct ElementReference;
            public readonly struct MarkupString(string value) { public string Value => value; }
            public readonly struct EventCallback
            {
                public static readonly EventCallbackFactory Factory = new();
                public Task InvokeAsync() => Task.CompletedTask;
            }
            public readonly struct EventCallback<T> { public Task InvokeAsync(T value) => Task.CompletedTask; }
            public sealed class EventCallbackFactory
            {
                public EventCallback Create(object receiver, Action callback) => default;
                public EventCallback Create(object receiver, Func<Task> callback) => default;
                public EventCallback<T> Create<T>(object receiver, Action callback) => default;
                public EventCallback<T> Create<T>(object receiver, Func<Task> callback) => default;
                public EventCallback<T> Create<T>(object receiver, EventCallback<T> callback) => default;
                public EventCallback<EventArgs> CreateBinder<T>(object receiver, Action<T> setter, T existing, CultureInfo? culture = null) => default;
                public EventCallback<EventArgs> CreateBinder<T>(object receiver, Func<T, Task> setter, T existing, CultureInfo? culture = null) => default;
            }
            public static class BindConverter { public static string FormatValue<T>(T value, CultureInfo? culture = null) => value + ""; }
            public abstract class ComponentBase
            {
                protected virtual void BuildRenderTree(Rendering.RenderTreeBuilder builder) { }
                protected void StateHasChanged() { }
            }
        }
        namespace Microsoft.AspNetCore.Components.Web { public class MouseEventArgs : System.EventArgs; }
        namespace Microsoft.AspNetCore.Components.CompilerServices
        {
            using System;
            using System.Threading.Tasks;
            public static class RuntimeHelpers
            {
                public static T TypeCheck<T>(T value) => value;
                public static Func<T, Task> CreateInferredBindSetter<T>(Func<T, Task> callback, T value) => callback;
                public static Task InvokeAsynchronousDelegate(Func<Task> callback) => callback();
                public static EventCallback<T> CreateInferredEventCallback<T>(object receiver, Action<T> callback, T value) => default;
            }
        }
        namespace Microsoft.AspNetCore.Components.Rendering
        {
            using System;
            using System.Collections.Generic;
            public sealed class RenderTreeBuilder
            {
                public void OpenElement(int sequence, string name) { }
                public void CloseElement() { }
                public void OpenComponent<T>(int sequence) { }
                public void CloseComponent() { }
                public void AddAttribute(int sequence, string name, object? value = null) { }
                public void AddComponentParameter(int sequence, string name, object? value) { }
                public void AddMultipleAttributes(int sequence, IEnumerable<KeyValuePair<string, object>> values) { }
                public void AddContent(int sequence, object value) { }
                public void AddMarkupContent(int sequence, string value) { }
                public void AddElementReferenceCapture(int sequence, Action<ElementReference> capture) { }
                public void AddComponentReferenceCapture(int sequence, Action<object> capture) { }
                public void AddEventPreventDefaultAttribute(int sequence, string name, bool value) { }
                public void AddEventStopPropagationAttribute(int sequence, string name, bool value) { }
                public void SetUpdatesAttributeName(string name) { }
                public void SetKey(object value) { }
            }
        }
        namespace App.Pages
        {
            public class Row : Microsoft.AspNetCore.Components.ComponentBase
            {
                public string? Title { get; set; }
                public int Size { get; set; }
                public Microsoft.AspNetCore.Components.EventCallback<int> SizeChanged { get; set; }
                public Microsoft.AspNetCore.Components.EventCallback OnClose { get; set; }
                public Microsoft.AspNetCore.Components.RenderFragment? ChildContent { get; set; }
                public Microsoft.AspNetCore.Components.RenderFragment<int>? Footer { get; set; }
            }
        }
        """;

    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(RazorMutantListTests).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private static CSharpMutationResult Mutate(string razor, MutationFilter filter)
    {
        CSharpCompilation compilation = TestCompiler.Compile(
        [
            (Blazor, "Blazor.g.cs"),
            (Resource("Orders_razor.g.cs.txt"), "Razor/Pages/Orders_razor.g.cs"),
            (Resource("Orders_razor.decl.g.cs.txt"), "Razor/Pages/Orders_razor.decl.g.cs"),
        ]);
        return TestCompiler.Mutate(compilation, new CSharpMutationOptions
        {
            Filter = filter,
            ReadRazorFile = path => path == "/app/Pages/Orders.razor" ? SourceText.From(razor) : null,
        });
    }

    [Fact]
    public void Every_mutant_of_a_component()
    {
        string razor = Resource("Orders.razor.txt");
        const string expected = """
            39 string.to-empty: "n" => ""
            42 initializer.collection-expression-to-empty: ["a", "b"] => (string[])[]
            42 string.to-empty: "a" => ""
            42 string.to-empty: "b" => ""
            43 string.to-empty: "<hr>" => ""
            50 block.remove: { Count = 0; } => { } [off]
            50 statement.remove-expression: Count = 0; => { } [off]
            52 block.remove: { await Saved.InvokeAsync(Count); StateHasChanged(); } => { }
            53 statement.remove-expression: await Saved.InvokeAsync(Count); => { }
            54 statement.remove-void-call: StateHasChanged(); => { }
            5 blazor.remove-markup: <h1 class="title" data-x='one'>Orders &amp; more</h1> => @* removed *@
            7 blazor.remove-attribute: title="@Name" => @* removed *@
            7 blazor.remove-attribute: class="wide @(Count > 3 ? "big" : "small")" => @* removed *@
            7 conditional.to-true: Count > 3 => true
            7 conditional.to-false: Count > 3 => false
            7 conditional.negate: Count > 3 => !(Count > 3)
            7 rel.gt-to-ge: Count > 3 => Count >= 3
            7 rel.gt-to-le: Count > 3 => Count <= 3
            7 string.to-empty: "big" => ""
            7 string.to-empty: "small" => ""
            7 blazor.remove-attribute: hidden="@(Count == 0)" => @* removed *@
            7 eq.eq-to-ne: Count == 0 => Count != 0
            7 blazor.remove-output: @Count => @* removed *@
            7 blazor.remove-markup: of => @* removed *@
            7 blazor.remove-output: @(Count + 1) => @* removed *@
            7 arith.plus-to-minus: Count + 1 => Count - 1
            7 blazor.remove-markup: : => @* removed *@
            7 blazor.remove-output: @Name => @* removed *@
            8 blazor.remove-static-attribute: type="button" => @* removed *@
            8 blazor.remove-static-attribute: disabled => @* removed *@
            8 blazor.remove-event-handler: @onclick="Add" => @* removed *@
            8 blazor.remove-event-modifier: @onclick:preventDefault => @* removed *@
            8 bool.true-to-false: true => false
            8 blazor.remove-markup: Add => @* removed *@
            9 blazor.remove-event-handler: @onclick="() => Count--" => @* removed *@
            9 blazor.remove-event-modifier: @onclick:stopPropagation => @* removed *@
            9 blazor.remove-markup: Remove => @* removed *@
            10 blazor.remove-attribute: @bind="Name" => @* @bind="Name" without showing the value *@
            10 blazor.bind-one-way: @bind="Name" => @* @bind keeps showing the value but no longer writes it back *@
            10 blazor.remove-static-attribute: type="number" => @* removed *@
            10 blazor.remove-attribute: @bind-value="Count" => @* @bind-value="Count" without showing the value *@
            10 blazor.bind-one-way: @bind-value="Count" => @* @bind keeps showing the value but no longer writes it back *@
            11 blazor.remove-attribute: @bind="Name" => @* @bind="Name" without showing the value *@
            11 blazor.bind-one-way: @bind="Name" => @* @bind keeps showing the value but no longer writes it back *@
            11 blazor.skip-bind-after: Changed => global::System.Threading.Tasks.Task.CompletedTask
            11 blazor.remove-ref: @ref="_input" => @* removed *@
            12 conditional.to-true: Count > 2 => true
            12 conditional.to-false: Count > 2 => false
            12 conditional.negate: Count > 2 => !(Count > 2)
            12 rel.gt-to-ge: Count > 2 => Count >= 2
            12 rel.gt-to-le: Count > 2 => Count <= 2
            13 block.remove: { <ul> @foreach (string item in Items) { <li @key="item">@item <b>x</b></li> } </ul> } => { }
            16 block.remove: { <li @key="item">@item <b>x</b></li> } => { }
            17 blazor.remove-key: @key="item" => @* removed *@
            17 blazor.remove-output: @item => @* removed *@
            17 blazor.remove-markup: <b>x</b> => @* removed *@
            23 blazor.remove-markup: <em>Few</em> => @* removed *@
            25 blazor.remove-parameter: Title="Static" => @* removed *@
            25 blazor.remove-parameter: Size="Count * 2" => @* removed *@
            25 arith.mul-to-div: Count * 2 => Count / 2
            25 blazor.remove-event-handler: OnClose="Close" => @* removed *@
            25 blazor.remove-child-content: <Row => @* removed *@
            25 blazor.remove-markup: Body => @* removed *@
            25 blazor.remove-output: @Count => @* removed *@
            25 blazor.remove-ref: @ref="_row" => @* removed *@
            26 blazor.remove-parameter: Title="@Name" => @* removed *@
            26 blazor.remove-parameter: data-extra="7" => @* removed *@
            26 blazor.remove-parameter: Size="Count" => @* removed *@
            27 blazor.remove-child-content: <ChildContent => @* removed *@
            27 blazor.remove-markup: <i>Inner</i> => @* removed *@
            28 blazor.remove-child-content: <Footer => @* removed *@
            28 blazor.remove-output: @size => @* removed *@
            28 blazor.remove-markup: px => @* removed *@
            31 arith.plus-to-minus: Count + 5 => Count - 5
            32 blazor.remove-output: @local => @* removed *@
            32 blazor.remove-output: @Html => @* removed *@
            33 blazor.remove-attribute: @attributes="Extra" => @* removed *@
            33 blazor.remove-attribute: style=@Name => @* removed *@
            35 blazor.remove-output: @Count => @* removed *@ [off]
            """;

        CSharpMutationResult result = Mutate(razor, new MutationFilter { IncludeMutators = ["blazor.*"] });

        Assert.Empty(result.UnresolvedErrors);
        Assert.All(result.Mutants, m => Assert.Equal("/app/Pages/Orders.razor", m.FilePath));
        Assert.All(result.Mutants, m => Assert.Equal(m.OriginalText, razor.Substring(m.Location.SpanStart, m.Location.SpanLength)));
        Assert.All(result.Mutants, m => Assert.Equal(m.Location.StartColumn - 1, m.Location.SpanStart - (razor.LastIndexOf('\n', Math.Max(0, m.Location.SpanStart - 1)) + 1)));
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', result.Mutants.Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}{(m.Status == MutantStatus.Ignored ? " [off]" : "")}")));
    }

    [Fact]
    public void Every_playwright_mutant_of_a_component()
    {
        string razor = Resource("Orders.razor.txt");
        const string expected = """
            5 playwright.page.hide-element: <h1 class="title" data-x='one'> => @* hidden: <h1 class="title" data-x='one'> *@
            5 playwright.page.lose-role: <h1 => <div
            7 playwright.page.hide-element: <p => <p style="display:none!important"
            8 playwright.page.hide-element: <button => <button style="display:none!important"
            8 playwright.page.lose-role: <button => <span
            9 playwright.page.hide-element: <button => <button style="display:none!important"
            9 playwright.page.disable-control: <button => <button disabled
            9 playwright.page.lose-role: <button => <span
            10 playwright.page.hide-element: <input => <input style="display:none!important"
            10 playwright.page.disable-control: <input => <input disabled
            10 playwright.page.hide-element: <input => <input style="display:none!important"
            10 playwright.page.disable-control: <input => <input disabled
            11 playwright.page.hide-element: <input => <input style="display:none!important"
            11 playwright.page.disable-control: <input => <input disabled
            17 playwright.page.hide-element: <li => <li style="display:none!important"
            """;

        CSharpMutationResult result = Mutate(razor, new MutationFilter { IncludeMutators = ["playwright.*"] });

        Assert.Empty(result.UnresolvedErrors);
        Mutant[] mutants = [.. result.Mutants.Where(m => m.MutatorId.StartsWith("playwright.", StringComparison.Ordinal))];
        Assert.All(mutants, m => Assert.Equal(m.OriginalText, razor.Substring(m.Location.SpanStart, m.Location.SpanLength)));
        Assert.Equal(expected.ReplaceLineEndings("\n"), string.Join('\n', mutants.Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}")));
    }

    [Fact]
    public void Attributes_and_elements_in_every_kind_of_block()
    {
        const string razor = """
            <a href="/one" class="x" style="top:0">1</a>
            <a href="/two" style="top:0" hidden>2</a>
            <div href="/three">3</div>
            <b @rendermode="Mode">4</b>
            <i title="i">5</i>
            <u title="u">6</u>
            """;
        const string generated = """
            #line hidden
            namespace App.Pages
            {
                using global::Microsoft.AspNetCore.Components;
                public class T : ComponentBase
                {
                    public int Mode;
                    protected override void BuildRenderTree(global::Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder __builder)
                    {
                        __builder.OpenElement(0, "a");
                        __builder.AddAttribute(1, "href", "/one");
                        __builder.AddAttribute(2, "class", "x");
                        __builder.AddAttribute(3, "style", "top:0");
                        __builder.CloseElement();
                        __builder.OpenElement(4, "a");
                        __builder.AddAttribute(5, "href", "/two");
                        __builder.AddAttribute(6, "style", "top:0");
                        __builder.AddAttribute(7, "hidden");
                        __builder.CloseElement();
                        __builder.OpenElement(8, "div");
                        __builder.AddAttribute(9, "href", "/three");
                        __builder.CloseElement();
                        __builder.OpenElement(10, "b");
                        __builder.AddComponentRenderMode(
            #line (4,17)-(4,21) "/app/Pages/Orders.razor"
            Mode
            #line hidden
                        );
                        __builder.CloseElement();
                        switch (0)
                        {
                            default:
                                __builder.OpenElement(11, "i");
                                __builder.AddAttribute(12, "title", "i");
                                __builder.CloseElement();
                                break;
                        }

                        if (__builder != null)
                            __builder.OpenElement(13, "u");
                    }
                }
            }
            """;
        const string expected = """
            1 playwright.page.hide-element: <a => <a hidden
            1 blazor.remove-static-attribute: href="/one" => @* removed *@
            1 playwright.page.break-link: href="/one" => href="javascript:void(0)"
            1 blazor.remove-static-attribute: class="x" => @* removed *@
            1 blazor.remove-static-attribute: style="top:0" => @* removed *@
            2 blazor.remove-static-attribute: href="/two" => @* removed *@
            2 playwright.page.break-link: href="/two" => href="javascript:void(0)"
            2 blazor.remove-static-attribute: style="top:0" => @* removed *@
            2 blazor.remove-static-attribute: hidden => @* removed *@
            3 blazor.remove-static-attribute: href="/three" => @* removed *@
            4 blazor.remove-render-mode: @rendermode="Mode" => @* removed *@
            5 playwright.page.hide-element: <i => <i style="display:none!important"
            5 blazor.remove-static-attribute: title="i" => @* removed *@
            5 playwright.page.change-label: title="i" => title="mutated"
            """;

        CSharpMutationResult result = TestCompiler.Mutate(
            TestCompiler.Compile([(Blazor.Replace("public void SetKey(", "public void AddComponentRenderMode(object value) { } public void SetKey(", StringComparison.Ordinal), "Blazor.g.cs"), (generated, "Razor/Pages/Orders_razor.g.cs")]),
            new CSharpMutationOptions { Filter = new MutationFilter { IncludeMutators = ["playwright.*", "blazor.*"] }, ReadRazorFile = path => path == "/app/Pages/Orders.razor" ? SourceText.From(razor) : null });

        Assert.Multiple(
            () => result.UnresolvedErrors.ShouldBeEmpty(),
            () => string.Join('\n', result.Mutants.Select(m => $"{m.Location.StartLine} {MutantList.Line(m)}")).ShouldBe(expected.ReplaceLineEndings("\n")));
    }

    [Fact]
    public void A_razor_file_is_read_with_its_encoding_or_not_at_all()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "<p>é</p>", System.Text.Encoding.Unicode);
            MutateNet.CSharp.Razor.RazorDocument.ReadFile(path)!.ToString().ShouldBe("<p>é</p>");
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Multiple(
            () => MutateNet.CSharp.Razor.RazorDocument.ReadFile(path).ShouldBeNull(),
            () => MutateNet.CSharp.Razor.RazorDocument.ReadFile(Path.GetTempPath()).ShouldBeNull()); // a folder: no access
    }
}
