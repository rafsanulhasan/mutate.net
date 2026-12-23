using Bank.Application;
using Bank.Application.Accounts;
using Bank.Application.Customers;
using Bank.Domain;
using Bank.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bank.Operations.Tests;

/// <summary>A bUnit context over the bank's own services, on 15 June 2026.</summary>
public abstract class OperationsContext : BunitContext
{
    protected OperationsContext() => Services.AddBankApplication().AddBankInfrastructure(o => o.FixedNow = new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero));

    protected T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    protected async Task<Customer> CustomerAsync(string name = "Alex Example") =>
        (await Get<CustomerService>().RegisterAsync(new RegisterCustomer(name, new DateOnly(1985, 3, 1), "NL", Segment.Retail, 4000m))).Value!;

    protected async Task<Account> AccountAsync(Customer customer, decimal balance, string currency = "EUR")
    {
        AccountService accounts = Get<AccountService>();
        Account account = (await accounts.OpenAsync(customer.Id, "CUR", currency)).Value!;
        if (balance > 0m)
        {
            await accounts.DepositAsync(account.Id, balance, "Opening deposit");
        }

        return account;
    }
}
