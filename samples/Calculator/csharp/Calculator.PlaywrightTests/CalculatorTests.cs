namespace Calculator.PlaywrightTests;

public sealed class CalculatorTests(Browser browser) : IClassFixture<Browser>, IAsyncLifetime
{
    private IPage _page = null!;

    public async ValueTask InitializeAsync()
    {
        _page = await browser.NewPageAsync();
        await _page.GotoAsync("/");
    }

    public async ValueTask DisposeAsync() => await _page.CloseAsync();

    [Fact]
    public async Task Works_out_an_expression_and_keeps_it()
    {
        await Expect(_page.GetByText("Nothing yet.")).ToBeVisibleAsync();
        await EvaluateAsync("2 * sqrt(9)");

        await Expect(_page.GetByRole(AriaRole.Status)).ToHaveTextAsync("6");
        await Expect(_page.GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["2 * sqrt(9) = 6"]);
        await Expect(_page.GetByLabel("Expression")).ToBeEmptyAsync();

        await _page.GetByRole(AriaRole.Button, new() { Name = "Clear history" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Says_what_is_wrong_with_an_expression()
    {
        await EvaluateAsync("pi = 3");

        await Expect(_page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("'pi' cannot be changed");
        await Expect(_page.GetByLabel("Expression")).ToHaveValueAsync("pi = 3");
    }

    [Fact]
    public async Task Adds_to_the_memory_and_recalls_it()
    {
        await Expect(_page.GetByRole(AriaRole.Button, new() { Name = "Recall memory" })).ToBeDisabledAsync();
        await EvaluateAsync("5");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Add to memory" }).ClickAsync();
        await EvaluateAsync("1");
        await Expect(_page.GetByTestId("memory")).ToHaveTextAsync("5");

        await _page.GetByRole(AriaRole.Button, new() { Name = "Recall memory" }).ClickAsync();
        await Expect(_page.GetByRole(AriaRole.Status)).ToHaveTextAsync("5");
    }

    [Fact]
    public async Task Links_to_the_functions()
    {
        await _page.GetByText("Functions").ClickAsync();

        await Expect(_page).ToHaveTitleAsync("Functions");
    }

    private async Task EvaluateAsync(string expression)
    {
        await _page.GetByLabel("Expression").FillAsync(expression);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Work out" }).ClickAsync();
    }
}
