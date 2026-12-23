using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.JSInterop;

namespace Shop.Components;

/// <summary>A component written without Razor: loads its results once and focuses the first one.</summary>
public sealed class ProductSearch : ComponentBase
{
    private IReadOnlyList<string>? _results;

    [Parameter] public Func<Task<IReadOnlyList<string>>> Load { get; set; } = () => Task.FromResult<IReadOnlyList<string>>([]);

    [Inject] public IJSRuntime Script { get; set; } = default!;

    protected override async Task OnInitializedAsync() => _results = await Load();

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await Script.InvokeVoidAsync("shop.focus", "results");
        }
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "id", "results");
        builder.AddContent(2, _results is null ? "Loading..." : string.Join(", ", _results));
        builder.CloseElement();
    }
}
