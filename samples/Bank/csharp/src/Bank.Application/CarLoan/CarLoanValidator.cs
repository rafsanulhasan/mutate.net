using Bank.Domain;

namespace Bank.Application.CarLoan;

public sealed class CarLoanValidator : Validator<ProductRequest>
{
    public const decimal MaxAmount = 120000m;

    public const int MinTerm = 12;

    public const int MaxTerm = 84;

    public CarLoanValidator()
    {
        RuleFor(r => r.CustomerId != Guid.Empty, "customer.required", "A customer is required.");
        RuleFor(r => r.Amount > 0m, "amount.positive", "The amount must be positive.");
        RuleFor(r => r.Amount <= MaxAmount, "amount.max", $"The amount may not exceed {MaxAmount}.");
        RuleFor(r => r.TermMonths >= MinTerm && r.TermMonths <= MaxTerm, "term.range", $"The term must be {MinTerm} to {MaxTerm} months.");
        RuleFor(r => Currencies.IsSupported(r.Currency), "currency.unsupported", "The currency is not supported.");
        RuleFor(r => r.Purpose is null || r.Purpose.Length <= 200, "purpose.length", "The purpose is too long.");
    }
}
