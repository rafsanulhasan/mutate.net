using Bank.Application;
using Bank.Application.Savings;
using Bank.Domain;

namespace Bank.Operations.Tests;

public sealed class PageTests : OperationsContext
{
    [Fact]
    public async Task Month_end_shows_what_each_product_booked()
    {
        Customer customer = await CustomerAsync();
        await Get<SavingsService>().OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"));
        int closed = 0;
        var panel = Render<MonthEndPanel>(p => p.Add(c => c.OnClosed, () => closed++));
        Assert.Equal("Close June 2026", panel.Find("button").TextContent);
        Assert.Empty(panel.FindAll("table"));
        await panel.Find("button").ClickAsync();

        Assert.Equal(["SAV7", "1", "2.50 EUR"], panel.FindAll("td").Select(c => c.TextContent));
        Assert.Equal("1 contracts, 2.50 EUR net", panel.Find(".summary").TextContent);
        Assert.False(panel.Find("button").HasAttribute("disabled"));
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task The_page_books_on_an_account_of_the_chosen_customer()
    {
        Customer customer = await CustomerAsync();
        await AccountAsync(customer, 100m);
        var page = Render<OperationsPage>();
        Assert.Empty(page.FindAll("table"));
        page.Find("select").Change(customer.Id.ToString());
        Assert.Equal("100.00 EUR", page.Find("td .amount").TextContent);
        Assert.Empty(page.FindAll("form"));

        await page.Find("button.book").ClickAsync();
        page.Find(".value").Change("900");
        page.Find(".description").Change("salary");
        await page.Find("form").SubmitAsync();
        Assert.Equal("Booked. The new balance is 1,000.00.", page.Find(".message").TextContent);
        Assert.Equal("1,000.00 EUR", page.Find("td .amount").TextContent);
        Assert.Equal("selected", page.Find("tbody tr").ClassName);

        page.Find("select").Change("");
        Assert.Empty(page.FindAll("table"));
        Assert.Empty(page.FindAll(".message"));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task Freezing_an_account_closes_its_form()
    {
        Customer customer = await CustomerAsync();
        Account account = await AccountAsync(customer, 0m);
        var page = Render<OperationsPage>();
        page.Find("select").Change(customer.Id.ToString());
        await page.Find("button.book").ClickAsync();
        await page.Find("button.freeze").ClickAsync();
        Assert.Equal(AccountStatus.Frozen, account.Status);
        Assert.Empty(page.FindAll("form"));
        Assert.Equal("Frozen", page.Find(".badge").TextContent);
        await page.Find("button.freeze").ClickAsync();
        Assert.Equal(AccountStatus.Open, account.Status);
        Assert.Equal("Open", page.Find(".badge").TextContent);
    }

    [Fact]
    public async Task Month_end_refreshes_the_accounts_on_the_page()
    {
        Customer customer = await CustomerAsync();
        await Get<SavingsService>().OpenAsync(new ProductRequest(customer.Id, 2000m, 0, "EUR"));
        var page = Render<OperationsPage>();
        page.Find("select").Change(customer.Id.ToString());
        await page.Find(".month-end button").ClickAsync();
        Assert.Equal("2,002.50 EUR", page.Find("tbody td .amount").TextContent);
    }
}
