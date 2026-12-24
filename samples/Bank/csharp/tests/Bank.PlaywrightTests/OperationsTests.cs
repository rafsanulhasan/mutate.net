namespace Bank.PlaywrightTests;

/// <summary>What a clerk does on the Blazor page, in a real browser.</summary>
public sealed class OperationsTests(BankBrowser browser) : IClassFixture<BankBrowser>, IAsyncLifetime
{
    private IPage _page = null!;
    private OperationsPage _operations = null!;

    public async ValueTask InitializeAsync()
    {
        _page = await browser.NewPageAsync();
        _operations = new OperationsPage(_page);
    }

    public async ValueTask DisposeAsync() => await _page.CloseAsync();

    [Fact]
    public async Task A_deposit_raises_the_balance()
    {
        await _operations.OpenForAsync("Dana Deposit", 100m);
        await Expect(_page.GetByRole(AriaRole.Heading, new() { Name = "Account operations" })).ToBeVisibleAsync();
        await _operations.Button("Book").ClickAsync();
        await _operations.BookAsync("900", "salary");

        await Expect(_operations.Message).ToHaveTextAsync("Booked. The new balance is 1,000.00.");
        await Expect(_operations.Account).ToContainTextAsync("1,000.00 EUR");
    }

    [Fact]
    public async Task A_withdrawal_needs_a_description_and_enough_money()
    {
        await _operations.OpenForAsync("Wim Cash", 50m);
        await _operations.Button("Book").ClickAsync();
        await _operations.BookAsync("20", "", withdraw: true);
        await Expect(_operations.Error).ToHaveTextAsync("Describe the booking.");

        await _operations.BookAsync("20", "cash", withdraw: true);
        await Expect(_operations.Message).ToHaveTextAsync("Booked. The new balance is 30.00.");
        await _operations.BookAsync("1000000", "too much", withdraw: true);
        await Expect(_operations.Error).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_frozen_account_takes_no_bookings()
    {
        await _operations.OpenForAsync("Fay Frozen", 10m);
        await _operations.Button("Freeze").ClickAsync();

        await Expect(_operations.Account).ToContainTextAsync("Frozen");
        await Expect(_operations.Button("Book")).ToBeDisabledAsync();
        await _operations.Button("Unfreeze").ClickAsync();
        await Expect(_operations.Button("Book")).ToBeEnabledAsync();
    }

    [Fact]
    public async Task Month_end_can_be_closed()
    {
        await _operations.OpenForAsync("Mo Month", 10m);
        await _page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Close ") }).ClickAsync();

        await Expect(_page.GetByText("contracts,")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_unknown_currency_has_no_rate()
    {
        IAPIResponse response = await _page.APIRequest.GetAsync("/api/rates/USD/XYZ");
        await Expect(response).Not.ToBeOKAsync();
    }
}
