using Bank.Domain;
using Bank.Domain.Products;

namespace Bank.Application.PersonalLoan;

public sealed record PersonalLoanQuote(Guid CustomerId, decimal Amount, int TermMonths, decimal Rate, decimal MonthlyAmount, ProductTier Tier, bool ManualReview);

/// <summary>Quotes, opens and services PersonalLoan contracts.</summary>
public sealed class PersonalLoanService(
    ICustomerRepository customers,
    IAccountRepository accounts,
    ILedger ledger,
    IEnumerable<IContractRepository> stores,
    PersonalLoanCalculator calculator,
    PersonalLoanValidator validator,
    INotificationSender notifications,
    IClock clock) : IMonthEndParticipant
{
    public const string ProductCode = "PER12";

    private readonly IContractRepository _store = stores.Single(s => s.Product == ProductCode);

    public string Product => ProductCode;

    public async Task<Result<PersonalLoanQuote>> QuoteAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Error> errors = validator.Validate(request);
        if (errors.Count > 0)
        {
            return Result<PersonalLoanQuote>.Fail(errors);
        }

        Customer? customer = await customers.GetAsync(request.CustomerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<PersonalLoanQuote>.Fail(Error.NotFound("customer"));
        }

        if (!PersonalLoanPolicy.IsEligible(customer, clock.Today))
        {
            return Result<PersonalLoanQuote>.Fail(new Error("customer.notEligible", "The customer may not hold this product."));
        }

        ProductTier tier = PersonalLoanPolicy.TierFor(customer, request.Amount);
        bool review = PersonalLoanPolicy.NeedsManualReview(customer, request.Amount);
        decimal apr = calculator.Apr(customer.Risk, request.TermMonths) - PersonalLoanPolicy.TierDiscount(tier);
        decimal payment = calculator.MonthlyPayment(request.Amount, request.TermMonths, apr);
        if (!calculator.IsAffordable(payment, customer.MonthlyIncome))
        {
            return Result<PersonalLoanQuote>.Fail(new Error("loan.unaffordable", $"A payment of {payment} is too high for the income."));
        }

        return Result<PersonalLoanQuote>.Ok(new PersonalLoanQuote(customer.Id, request.Amount, request.TermMonths, apr, payment, tier, review));
    }

    public async Task<Result<ProductContract>> OpenAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        Result<PersonalLoanQuote> quote = await QuoteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!quote.IsSuccess)
        {
            return Result<ProductContract>.Fail(quote.Errors);
        }

        PersonalLoanQuote q = quote.Value!;
        if (q.ManualReview)
        {
            return Result<ProductContract>.Fail(new Error("review.required", "The request needs a manual review."));
        }

        var account = new Account(Guid.NewGuid(), request.CustomerId, ProductCode, request.Currency, clock.Today);
        await accounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
        account.ChangeOverdraft(request.Amount);
        await PostAsync(account, request.Amount, EntryKind.Payment, "Loan disbursement", cancellationToken).ConfigureAwait(false);
        var contract = new ProductContract(Guid.NewGuid(), request.CustomerId, account.Id, ProductCode, request.Amount, request.TermMonths, q.Rate, q.Tier, clock.Today);
        await _store.AddAsync(contract, cancellationToken).ConfigureAwait(false);
        await notifications.SendAsync(
            request.CustomerId,
            "PER12.opened",
            new Dictionary<string, string>
            {
                ["amount"] = request.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
                ["rate"] = q.Rate.ToString("P2", System.Globalization.CultureInfo.InvariantCulture),
                ["tier"] = q.Tier.ToString(),
            },
            cancellationToken).ConfigureAwait(false);
        return Result<ProductContract>.Ok(contract);
    }

    public async Task<decimal> PortfolioAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductContract> all = await _store.AllAsync(cancellationToken).ConfigureAwait(false);
        return all.Where(c => c.IsActiveOn(clock.Today)).Sum(c => c.Amount);
    }

    public async Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductContract> all = await _store.AllAsync(cancellationToken).ConfigureAwait(false);
        return all.GroupBy(c => c.Tier).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
    }

    public async Task<MonthEndResult> ApplyMonthEndAsync(DateOnly monthEnd, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ProductContract> all = await _store.AllAsync(cancellationToken).ConfigureAwait(false);
        decimal credited = 0m;
        decimal charged = 0m;
        int count = 0;
        foreach (ProductContract contract in all.Where(c => c.IsActiveOn(monthEnd)).OrderBy(c => c.StartsOn))
        {
            Account? account = await accounts.GetAsync(contract.AccountId, cancellationToken).ConfigureAwait(false);
            if (account is null || account.Status != AccountStatus.Open)
            {
                continue;
            }

            count++;
            decimal payment = calculator.MonthlyPayment(contract.Amount, contract.TermMonths, contract.Rate);
            decimal interest = Math.Round(Math.Max(0m, -account.Balance) * contract.Rate / 12m, 2);
            credited += await PostAsync(account, payment, EntryKind.Deposit, "Instalment received", cancellationToken).ConfigureAwait(false);
            charged += await PostAsync(account, interest, EntryKind.Fee, "Loan interest", cancellationToken).ConfigureAwait(false);
        }

        return new MonthEndResult(ProductCode, count, credited, charged);
    }

    /// <summary>Books an amount, a debit up to what is available, and returns what was booked.</summary>
    private async Task<decimal> PostAsync(Account account, decimal amount, EntryKind kind, string description, CancellationToken cancellationToken)
    {
        bool isCredit = kind is EntryKind.Deposit or EntryKind.Interest or EntryKind.TransferIn;
        decimal booked = isCredit ? amount : Math.Min(amount, account.Available);
        if (booked <= 0m)
        {
            return 0m;
        }

        if (isCredit)
        {
            account.Credit(booked);
        }
        else
        {
            account.Debit(booked);
        }

        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, booked, account.Currency, kind, clock.Now, description), cancellationToken).ConfigureAwait(false);
        return booked;
    }
}
