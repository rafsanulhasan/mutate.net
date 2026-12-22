using Bank.Domain;

namespace Bank.Application.Customers;

public sealed record RegisterCustomer(string Name, DateOnly DateOfBirth, string Country, Segment Segment, decimal MonthlyIncome);

public sealed class RegisterCustomerValidator : Validator<RegisterCustomer>
{
    private static readonly HashSet<string> SanctionedCountries = new(StringComparer.Ordinal) { "XX", "ZZ" };

    public RegisterCustomerValidator()
    {
        RuleFor(r => !string.IsNullOrWhiteSpace(r.Name), "name.required", "A name is required.");
        RuleFor(r => r.Name is null || r.Name.Length <= 100, "name.length", "The name is too long.");
        RuleFor(r => r.Country is { Length: 2 } && r.Country.All(char.IsUpper), "country.format", "Use a two-letter country code.");
        RuleFor(r => !SanctionedCountries.Contains(r.Country), "country.sanctioned", "The bank does not serve this country.");
        RuleFor(r => r.MonthlyIncome >= 0m, "income.negative", "The income cannot be negative.");
        RuleFor(r => r.DateOfBirth.Year >= 1900, "dob.range", "The date of birth is not plausible.");
    }
}

/// <summary>Registers customers and keeps their risk rating.</summary>
public sealed class CustomerService(ICustomerRepository customers, IAccountRepository accounts, RegisterCustomerValidator validator, IClock clock)
{
    public async Task<Result<Customer>> RegisterAsync(RegisterCustomer request, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Error> errors = validator.Validate(request);
        if (errors.Count > 0)
        {
            return Result<Customer>.Fail(errors);
        }

        if (request.DateOfBirth > clock.Today)
        {
            return Result<Customer>.Fail(new Error("dob.future", "The date of birth is in the future."));
        }

        RiskRating risk = InitialRisk(request);
        var customer = new Customer(Guid.NewGuid(), request.Name.Trim(), request.DateOfBirth, request.Country, risk, request.Segment, request.MonthlyIncome);
        await customers.AddAsync(customer, cancellationToken).ConfigureAwait(false);
        return Result<Customer>.Ok(customer);
    }

    public static RiskRating InitialRisk(RegisterCustomer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        int points = 0;
        if (request.Country is not ("NL" or "BE" or "DE" or "LU"))
        {
            points += 2;
        }

        if (request.Segment == Segment.Business)
        {
            points += 1;
        }

        if (request.MonthlyIncome == 0m)
        {
            points += 1;
        }
        else if (request.MonthlyIncome > 50000m)
        {
            points += 2;
        }

        return points switch
        {
            0 => RiskRating.Low,
            1 or 2 => RiskRating.Medium,
            _ => RiskRating.High,
        };
    }

    public async Task<Result<Customer>> ReviewRiskAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        Customer? customer = await customers.GetAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<Customer>.Fail(Error.NotFound("customer"));
        }

        IReadOnlyList<Account> held = await accounts.ByCustomerAsync(customerId, cancellationToken).ConfigureAwait(false);
        decimal overdrawn = held.Where(a => a.Balance < 0m).Sum(a => -a.Balance);
        RiskRating rating = customer.Risk;
        if (overdrawn > customer.MonthlyIncome * 3m && rating < RiskRating.High)
        {
            rating++;
        }
        else if (overdrawn == 0m && held.Count >= 2 && rating == RiskRating.Medium)
        {
            rating = RiskRating.Low;
        }

        Customer updated = customer with { Risk = rating };
        await customers.UpdateAsync(updated, cancellationToken).ConfigureAwait(false);
        return Result<Customer>.Ok(updated);
    }
}
