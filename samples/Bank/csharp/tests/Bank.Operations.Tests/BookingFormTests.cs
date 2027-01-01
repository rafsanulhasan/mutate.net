using Bank.Domain;

namespace Bank.Operations.Tests;

public sealed class BookingFormTests : OperationsContext
{
    private async Task<(Account Account, IRenderedComponent<BookingForm> Form, List<decimal> Booked)> FormAsync(decimal balance = 100m)
    {
        Account account = await AccountAsync(await CustomerAsync(), balance);
        var booked = new List<decimal>();
        return (account, Render<BookingForm>(p => p.Add(c => c.AccountId, account.Id).Add(c => c.OnBooked, booked.Add)), booked);
    }

    [Fact]
    public async Task A_deposit_is_booked_and_the_form_starts_again()
    {
        var (account, form, booked) = await FormAsync();
        form.Find(".value").Change("25.50");
        form.Find(".description").Change("cash");
        Assert.Equal("Deposit", form.Find("button").TextContent);
        await form.Find("form").SubmitAsync();

        Assert.Equal(125.50m, account.Balance);
        Assert.Equal([125.50m], booked);
        Assert.Equal("0", form.Find(".value").GetAttribute("value"));
        Assert.Equal("", form.Find(".description").GetAttribute("value") ?? "");
        Assert.False(form.Find("button").HasAttribute("disabled"));
        Assert.Empty(form.FindAll(".error"));
    }

    [Fact]
    public async Task A_withdrawal_takes_money_out()
    {
        var (account, form, booked) = await FormAsync();
        form.Find(".value").Change("40");
        form.Find(".description").Change("cash");
        form.Find(".withdraw").Change(true);
        Assert.Equal("Withdraw", form.Find("button").TextContent);
        await form.Find("form").SubmitAsync();
        Assert.Equal(60m, account.Balance);
        Assert.Equal([60m], booked);
    }

    [Fact]
    public async Task What_the_bank_refuses_is_shown_and_can_be_corrected()
    {
        var (account, form, booked) = await FormAsync();
        await form.Find("form").SubmitAsync();
        Assert.Equal("Describe the booking.", form.Find(".error").TextContent);
        form.Find(".description").Change("cash");
        await form.Find("form").SubmitAsync();
        Assert.Equal("The amount must be positive.", form.Find(".error").TextContent);
        Assert.Empty(booked);
        form.Find(".value").Change("1");
        await form.Find("form").SubmitAsync();
        Assert.Empty(form.FindAll(".error"));
        Assert.Equal(101m, account.Balance);
    }
}
