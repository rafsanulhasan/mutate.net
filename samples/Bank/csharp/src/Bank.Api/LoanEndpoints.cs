using Bank.Application;
using Bank.Application.CarLoan;
using Bank.Application.Mortgage;
using Bank.Application.PersonalLoan;
using Bank.Contracts;
using Bank.Domain;

namespace Bank.Api;

internal static class LoanEndpoints
{
    public static void MapLoans(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder loans = app.MapGroup("/api/loans");
        loans.MapPost("/mortgage/quote", async (LoanApplication a, MortgageService service, CancellationToken token) =>
            (await service.QuoteAsync(Request(a), token)).ToHttp(q => Offer(q.Amount, q.TermMonths, q.Rate, q.MonthlyAmount, q.Tier, q.ManualReview)));
        loans.MapPost("/personal/quote", async (LoanApplication a, PersonalLoanService service, CancellationToken token) =>
            (await service.QuoteAsync(Request(a), token)).ToHttp(q => Offer(q.Amount, q.TermMonths, q.Rate, q.MonthlyAmount, q.Tier, q.ManualReview)));
        loans.MapPost("/car/quote", async (LoanApplication a, CarLoanService service, CancellationToken token) =>
            (await service.QuoteAsync(Request(a), token)).ToHttp(q => Offer(q.Amount, q.TermMonths, q.Rate, q.MonthlyAmount, q.Tier, q.ManualReview)));
    }

    private static ProductRequest Request(LoanApplication a) => new(a.CustomerId, a.Amount, a.TermMonths, a.Currency);

    private static LoanOffer Offer(decimal amount, int months, decimal rate, decimal payment, ProductTier tier, bool review) =>
        new(amount, months, rate, payment, tier.ToString(), review);
}
