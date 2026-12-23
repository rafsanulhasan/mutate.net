using Bank.Application.Accounts;
using Bank.Application.Customers;
using Bank.Domain;

namespace Bank.Api;

/// <summary>Two customers with accounts, so the front ends have something to show in development.</summary>
internal static class DemoData
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        CustomerService customers = scope.ServiceProvider.GetRequiredService<CustomerService>();
        AccountService accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
        foreach ((string name, Segment segment, decimal income) in new[] { ("Alex Example", Segment.Retail, 4000m), ("Sam Sample", Segment.Premier, 9000m) })
        {
            Customer customer = (await customers.RegisterAsync(new RegisterCustomer(name, new DateOnly(1985, 3, 1), "NL", segment, income))).Value!;
            foreach ((string currency, decimal balance) in new[] { ("EUR", 2500m), ("USD", 750m) })
            {
                Account account = (await accounts.OpenAsync(customer.Id, "CUR", currency)).Value!;
                await accounts.DepositAsync(account.Id, balance, "Opening deposit");
            }
        }
    }
}
