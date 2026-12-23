using Bank.Application.Accounts;
using Bank.Domain;

namespace Bank.Operations.Tests;

public sealed class ComponentTests : OperationsContext
{
    [Theory]
    [InlineData(1234.5, "1,234.50 EUR", "amount")]
    [InlineData(0, "0.00 EUR", "amount")]
    [InlineData(-3, "-3.00 EUR", "amount negative")]
    public void An_amount_shows_its_currency_and_sign(decimal value, string text, string css)
    {
        var amount = Render<Amount>(p => p.Add(c => c.Value, value));
        Assert.Equal(text, amount.Find("span").TextContent);
        Assert.Equal(css, amount.Find("span").ClassName);
    }

    [Fact]
    public void An_amount_in_yen_has_no_decimals() =>
        Assert.Equal("1,250 JPY", Render<Amount>(p => p.Add(c => c.Value, 1250m).Add(c => c.Currency, "JPY")).Find("span").TextContent);

    [Theory]
    [InlineData(AccountStatus.Open, "open", "Open")]
    [InlineData(AccountStatus.Frozen, "frozen", "Frozen")]
    [InlineData(AccountStatus.Closed, "closed", "Closed")]
    public void A_badge_names_the_status(AccountStatus status, string css, string text) =>
        Assert.Equal(text, Render<StatusBadge>(p => p.Add(c => c.Status, status)).Find($".badge.{css}").TextContent);

    [Fact]
    public async Task The_picker_lists_customers_by_name_and_raises_the_choice()
    {
        Customer zoe = await CustomerAsync("Zoe");
        Customer adam = await CustomerAsync("Adam");
        var chosen = new List<Guid?>();
        var picker = Render<CustomerPicker>(p => p.Add(c => c.Customers, [zoe, adam]).Add(c => c.Selected, zoe.Id).Add(c => c.SelectedChanged, id => chosen.Add(id)));

        Assert.Equal(["Pick a customer", "Adam", "Zoe"], picker.FindAll("option").Select(o => o.TextContent));
        Assert.Equal([false, false, true], picker.FindAll("option").Select(o => o.HasAttribute("selected")));
        picker.Find("select").Change(adam.Id.ToString());
        picker.Find("select").Change("");
        Assert.Equal([adam.Id, null], chosen);
    }

    [Fact]
    public void An_empty_table_says_so()
    {
        var table = Render<AccountTable>(p => p.Add(c => c.Accounts, []));
        Assert.Equal("This customer has no open accounts.", table.Find("p.empty").TextContent);
        Assert.Empty(table.FindAll("table"));
    }

    [Fact]
    public void The_table_shows_accounts_and_raises_what_is_clicked()
    {
        var open = new AccountSummary(Guid.NewGuid(), "CUR", "EUR", 10m, 110m, AccountStatus.Open);
        var frozen = new AccountSummary(Guid.NewGuid(), "SAV7", "USD", 5m, 5m, AccountStatus.Frozen);
        Guid? selected = null;
        Guid? toggled = null;
        var table = Render<AccountTable>(p => p
            .Add(c => c.Accounts, [open, frozen])
            .Add(c => c.Selected, open.Id)
            .Add(c => c.OnSelect, id => selected = id)
            .Add(c => c.OnToggleFreeze, id => toggled = id));

        Assert.Equal(["CUR", "10.00 EUR", "110.00 EUR", "Open"], table.FindAll("tbody tr:first-child td").Take(4).Select(c => c.TextContent.Trim()));
        Assert.Equal(["SAV7", "5.00 USD", "5.00 USD", "Frozen"], table.FindAll("tbody tr:last-child td").Take(4).Select(c => c.TextContent.Trim()));
        Assert.Equal(["selected", null], table.FindAll("tbody tr").Select(r => r.GetAttribute("class")));
        Assert.Equal([false, true], table.FindAll("button.book").Select(b => b.HasAttribute("disabled")));
        Assert.Equal(["Freeze", "Unfreeze"], table.FindAll("button.freeze").Select(b => b.TextContent));
        Assert.Equal("2 accounts, 1 frozen", table.Find(".total").TextContent);
        table.Find("button.book").Click();
        table.FindAll("button.freeze")[1].Click();
        Assert.Equal(open.Id, selected);
        Assert.Equal(frozen.Id, toggled);
    }

    [Fact]
    public void One_account_is_not_plural()
    {
        var account = new AccountSummary(Guid.NewGuid(), "CUR", "EUR", 0m, 0m, AccountStatus.Open);
        Assert.Equal("1 account, 0 frozen", Render<AccountTable>(p => p.Add(c => c.Accounts, [account])).Find(".total").TextContent);
    }
}
