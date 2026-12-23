using Bank.Application.Accounts;
using Bank.Contracts;
using Bank.Domain;

namespace Bank.Api;

internal static class AccountEndpoints
{
    private const string CurrentAccount = "CUR";

    public static void MapAccounts(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/customers/{id:guid}/accounts", async (Guid id, AccountService service, CancellationToken token) =>
        {
            IReadOnlyList<AccountDetails> held = [.. (await service.SummariesAsync(id, token))
                .Select(a => new AccountDetails(a.Id, a.Product, a.Currency, a.Balance, a.Available, a.Status.ToString()))];
            return Results.Ok(held);
        });
        app.MapPost("/api/accounts", async (NewAccount request, AccountService service, CancellationToken token) =>
        {
            Result<Account> opened = await service.OpenAsync(request.CustomerId, CurrentAccount, request.Currency, cancellationToken: token);
            if (opened.IsSuccess && request.Deposit > 0m)
            {
                await service.DepositAsync(opened.Value!.Id, request.Deposit, "Opening deposit", token);
            }

            return opened.ToHttp(a => new AccountDetails(a.Id, a.Product, a.Currency, a.Balance, a.Available, a.Status.ToString()));
        });
    }
}
