using Bank.Domain;
using Bank.Domain.Products;

namespace Bank.Application.ForeignExchange;

public sealed record ForeignExchangeQuote(Guid CustomerId, decimal Amount, int TermMonths, decimal Rate, decimal MonthlyAmount, ProductTier Tier, bool ManualReview);

/// <summary>Quotes, opens and services ForeignExchange contracts.</summary>
public sealed class ForeignExchangeService(
    ICustomerRepository customers,
    IAccountRepository accounts,
    ILedger ledger,
    IEnumerable<IContractRepository> stores,
    ForeignExchangeCalculator calculator,
    ForeignExchangeValidator validator,
    INotificationSender notifications,
    IClock clock) : IMonthEndParticipant
{
    public const string ProductCode = "FOR15";

    private readonly IContractRepository _store = stores.Single(s => s.Product == ProductCode);

    public string Product => ProductCode;

    public async Task<Result<ForeignExchangeQuote>> QuoteAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Error> errors = validator.Validate(request);
        if (errors.Count > 0)
        {
            return Result<ForeignExchangeQuote>.Fail(errors);
        }

        Customer? customer = await customers.GetAsync(request.CustomerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<ForeignExchangeQuote>.Fail(Error.NotFound("customer"));
        }

        if (!ForeignExchangePolicy.IsEligible(customer, clock.Today))
        {
            return Result<ForeignExchangeQuote>.Fail(new Error("customer.notEligible", "The customer may not hold this product."));
        }

        ProductTier tier = ForeignExchangePolicy.TierFor(customer, request.Amount);
        bool review = ForeignExchangePolicy.NeedsManualReview(customer, request.Amount);
        IReadOnlyList<Account> held = await accounts.ByCustomerAsync(customer.Id, cancellationToken).ConfigureAwait(false);
        int ageDays = held.Count == 0 ? 0 : held.Max(a => clock.Today.DayNumber - a.OpenedOn.DayNumber);
        var signals = new RiskSignals(request.Amount, customer.Country != "NL", held.Count == 0, 0, ageDays);
        int score = calculator.Score(signals);
        Decision decision = calculator.Decide(score);
        if (decision == Decision.Block)
        {
            return Result<ForeignExchangeQuote>.Fail(new Error("risk.blocked", $"Blocked with a score of {score}."));
        }

        decimal fee = calculator.Fee(request.Amount, customer.Country != "NL");
        return Result<ForeignExchangeQuote>.Ok(new ForeignExchangeQuote(customer.Id, request.Amount, request.TermMonths, score / 100m, fee, tier, review || decision == Decision.Review));
    }

    public async Task<Result<ProductContract>> OpenAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        Result<ForeignExchangeQuote> quote = await QuoteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!quote.IsSuccess)
        {
            return Result<ProductContract>.Fail(quote.Errors);
        }

        ForeignExchangeQuote q = quote.Value!;
        if (q.ManualReview)
        {
            return Result<ProductContract>.Fail(new Error("review.required", "The request needs a manual review."));
        }

        var account = new Account(Guid.NewGuid(), request.CustomerId, ProductCode, request.Currency, clock.Today);
        await accounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
        await PostAsync(account, request.Amount, EntryKind.Deposit, "Funding", cancellationToken).ConfigureAwait(false);
        await PostAsync(account, q.MonthlyAmount, EntryKind.Fee, "Set-up charge", cancellationToken).ConfigureAwait(false);
        var contract = new ProductContract(Guid.NewGuid(), request.CustomerId, account.Id, ProductCode, request.Amount, request.TermMonths, q.Rate, q.Tier, clock.Today);
        await _store.AddAsync(contract, cancellationToken).ConfigureAwait(false);
        await notifications.SendAsync(
            request.CustomerId,
            "FOR15.opened",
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
            IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
            decimal volume = entries.Where(e => !e.IsCredit && e.Kind != EntryKind.Fee).Sum(e => e.Amount);
            decimal fee = calculator.Fee(volume, false);
            if (volume > 0m)
            {
                charged += await PostAsync(account, fee, EntryKind.Fee, "Monthly service charge", cancellationToken).ConfigureAwait(false);
            }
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
