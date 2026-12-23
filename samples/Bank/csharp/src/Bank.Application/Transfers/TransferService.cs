using Bank.Domain;

namespace Bank.Application.Transfers;

public sealed record TransferRequest(Guid From, Guid To, decimal Amount, string Reference, bool Instant = false);

public sealed record TransferReceipt(Guid Id, decimal Debited, decimal Credited, decimal Fee, decimal Rate);

/// <summary>Moves money between accounts, across currencies, with fees and limits.</summary>
public sealed class TransferService(IAccountRepository accounts, ICustomerRepository customers, ILedger ledger, IExchangeRates rates, IClock clock)
{
    public const decimal InstantFee = 0.50m;
    public const decimal ForeignFeeRate = 0.0025m;
    public const decimal MinimumForeignFee = 2.00m;
    public const decimal LargeTransfer = 15000m;

    public async Task<Result<TransferReceipt>> TransferAsync(TransferRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Amount <= 0m)
        {
            return Result<TransferReceipt>.Fail(new Error("amount.positive", "The amount must be positive."));
        }

        if (request.From == request.To)
        {
            return Result<TransferReceipt>.Fail(new Error("transfer.sameAccount", "Pick two different accounts."));
        }

        if (string.IsNullOrWhiteSpace(request.Reference) || request.Reference.Length > 140)
        {
            return Result<TransferReceipt>.Fail(new Error("reference.invalid", "A reference of 1 to 140 characters is required."));
        }

        Account? from = await accounts.GetAsync(request.From, cancellationToken).ConfigureAwait(false);
        Account? to = await accounts.GetAsync(request.To, cancellationToken).ConfigureAwait(false);
        if (from is null || to is null)
        {
            return Result<TransferReceipt>.Fail(Error.NotFound("account"));
        }

        if (from.Status != AccountStatus.Open || to.Status != AccountStatus.Open)
        {
            return Result<TransferReceipt>.Fail(new Error("account.notOpen", "Both accounts must be open."));
        }

        Customer? owner = await customers.GetAsync(from.CustomerId, cancellationToken).ConfigureAwait(false);
        if (owner is null)
        {
            return Result<TransferReceipt>.Fail(Error.NotFound("customer"));
        }

        if (request.Amount >= LargeTransfer && owner.Risk >= RiskRating.High)
        {
            return Result<TransferReceipt>.Fail(new Error("transfer.review", "Large transfers of high-risk customers need a review."));
        }

        decimal rate = 1m;
        decimal fee = request.Instant ? InstantFee : 0m;
        if (from.Currency != to.Currency)
        {
            decimal? quoted = await rates.RateAsync(from.Currency, to.Currency, cancellationToken).ConfigureAwait(false);
            if (quoted is null)
            {
                return Result<TransferReceipt>.Fail(new Error("fx.unavailable", $"No rate for {from.Currency}/{to.Currency}."));
            }

            rate = quoted.Value;
            fee += Math.Max(MinimumForeignFee, Math.Round(request.Amount * ForeignFeeRate, 2));
        }

        decimal debit = request.Amount + fee;
        if (debit > from.Available)
        {
            return Result<TransferReceipt>.Fail(new Error("funds.insufficient", $"Only {from.Available} is available."));
        }

        decimal credit = Math.Round(request.Amount * rate, Currencies.DecimalPlaces(to.Currency));
        if (credit <= 0m)
        {
            return Result<TransferReceipt>.Fail(new Error("amount.tooSmall", $"The amount is nothing in {to.Currency}."));
        }

        from.Debit(debit);
        to.Credit(credit);
        var id = Guid.NewGuid();
        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), from.Id, request.Amount, from.Currency, EntryKind.TransferOut, clock.Now, request.Reference), cancellationToken).ConfigureAwait(false);
        if (fee > 0m)
        {
            await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), from.Id, fee, from.Currency, EntryKind.Fee, clock.Now, "Transfer fee"), cancellationToken).ConfigureAwait(false);
        }

        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), to.Id, credit, to.Currency, EntryKind.TransferIn, clock.Now, request.Reference), cancellationToken).ConfigureAwait(false);
        return Result<TransferReceipt>.Ok(new TransferReceipt(id, debit, credit, fee, rate));
    }

    public async Task<IReadOnlyList<Result<TransferReceipt>>> BatchAsync(IEnumerable<TransferRequest> requests, CancellationToken cancellationToken = default)
    {
        var results = new List<Result<TransferReceipt>>();
        foreach (TransferRequest request in requests.OrderByDescending(r => r.Instant).ThenBy(r => r.Amount))
        {
            results.Add(await TransferAsync(request, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }
}
