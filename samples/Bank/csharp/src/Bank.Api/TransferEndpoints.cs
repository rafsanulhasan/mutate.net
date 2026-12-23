using Bank.Application;
using Bank.Application.Transfers;
using Bank.Contracts;

namespace Bank.Api;

internal static class TransferEndpoints
{
    public static void MapTransfers(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/transfers", async (NewTransfer request, TransferService service, CancellationToken token) =>
        {
            var transfer = new TransferRequest(request.From, request.To, request.Amount, Formats.MaskNumbers(request.Reference), request.Instant);
            return (await service.TransferAsync(transfer, token)).ToHttp(r => new TransferDetails(r.Id, r.Debited, r.Credited, r.Fee, r.Rate));
        });
        app.MapGet("/api/rates/{from}/{to}", async (string from, string to, IExchangeRates rates, CancellationToken token) =>
            await rates.RateAsync(from, to, token) is decimal rate ? Results.Ok(rate) : Results.NotFound());
    }
}
