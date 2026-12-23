using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Shop.Components.Tests;

public sealed class ComponentTests : BunitContext
{
    [Fact]
    public void Plus_raises_the_new_value()
    {
        int? raised = null;
        var picker = Render<QuantityPicker>(p => p.Add(c => c.Value, 2).Add(c => c.ValueChanged, v => raised = v));
        picker.Find("button.plus").Click();
        Assert.Equal(3, raised);
        picker.Find("button.minus").Click();
        Assert.Equal(2, raised);
    }

    [Fact]
    public void Plus_is_disabled_at_the_limit()
    {
        var picker = Render<QuantityPicker>(p => p.Add(c => c.Value, 5));
        Assert.True(picker.Find("button.plus").HasAttribute("disabled"));
        Assert.Equal("Limit reached", picker.Find("em.limit").TextContent);
    }

    [Fact]
    public void Panel_opens_on_click()
    {
        var panel = Render<Panel>(p => p.Add(c => c.Title, "Details").AddChildContent("<b>hi</b>"));
        Assert.Empty(panel.FindAll(".body"));
        panel.Find("h2").Click();
        Assert.Equal("hi", panel.Find(".body b").TextContent);
    }

    [Fact]
    public void Cart_shows_its_items_and_total()
    {
        var cart = new CartService();
        Services.AddSingleton(cart);
        var list = Render<CartList>();
        Assert.NotNull(list.Find("p.empty"));
        list.InvokeAsync(() => cart.Add(new CartItem("Tea", 2.5m, 2)));
        Assert.Equal("Tea", list.Find("li .name").TextContent);
        Assert.Equal("5.00", list.Find(".total").TextContent);
        list.Find("a.remove").Click();
        Assert.Empty(list.FindAll("li"));
    }

    [Fact]
    public void A_valid_checkout_pays()
    {
        string? paid = null;
        var form = Render<CheckoutForm>(p => p.Add(c => c.Total, 12m).Add(c => c.OnPaid, e => paid = e));
        Assert.Equal("12 EUR", form.Find(".price").TextContent);
        form.Find("#email").Change("a@b.example");
        form.Find("form").Submit();
        Assert.Equal("a@b.example", paid);
        Assert.EndsWith("/orders", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_shows_the_loaded_products()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var search = Render<ProductSearch>(p => p.Add(c => c.Load, () => Task.FromResult<IReadOnlyList<string>>(["Tea", "Mug"])));
        Assert.Equal("Tea, Mug", search.Find("#results").TextContent);
    }

    [Fact]
    public void Typing_a_note_saves_it()
    {
        List<string> saved = [];
        var editor = Render<NoteEditor>(p => p.Add(c => c.OnSave, saved.Add));
        editor.Find("textarea").Input("milk");
        editor.Find("textarea").KeyDown("a");
        Assert.Equal(["milk"], saved);
        Assert.Equal("milk", editor.Find("textarea").GetAttribute("value"));
        editor.Find("textarea").KeyDown("Escape");
        Assert.Equal(["milk", ""], saved);
        Assert.True(editor.Instance.HasHelp);
        Assert.NotNull(editor.Instance.Reference);
    }
}
