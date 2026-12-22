using System.Globalization;
using System.Text;
using Bank.Domain;

namespace Bank.Application.Statements;

public sealed record StatementLine(DateOnly Date, string Description, decimal Amount, decimal Balance);

public sealed record Statement(Guid AccountId, int Year, int Month, decimal Opening, decimal Closing, decimal Credits, decimal Debits, IReadOnlyList<StatementLine> Lines, IReadOnlyDictionary<EntryKind, decimal> ByKind);

/// <summary>Builds monthly statements from the ledger.</summary>
public sealed class StatementService(IAccountRepository accounts, ILedger ledger)
{
    public async Task<Result<Statement>> BuildAsync(Guid accountId, int year, int month, CancellationToken cancellationToken = default)
    {
        if (month < 1 || month > 12)
        {
            return Result<Statement>.Fail(new Error("month.invalid", "The month must be 1 to 12."));
        }

        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<Statement>.Fail(Error.NotFound("account"));
        }

        IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        var first = new DateOnly(year, month, 1);
        DateOnly next = first.AddMonths(1);
        decimal opening = entries.Where(e => DateOf(e) < first).Sum(e => e.SignedAmount);
        LedgerEntry[] inMonth = [.. entries.Where(e => DateOf(e) >= first && DateOf(e) < next).OrderBy(e => e.BookedAt)];
        var lines = new List<StatementLine>(inMonth.Length);
        decimal balance = opening;
        foreach (LedgerEntry entry in inMonth)
        {
            balance += entry.SignedAmount;
            lines.Add(new StatementLine(DateOf(entry), entry.Description, entry.SignedAmount, balance));
        }

        decimal credits = inMonth.Where(e => e.IsCredit).Sum(e => e.Amount);
        decimal debits = inMonth.Where(e => !e.IsCredit).Sum(e => e.Amount);
        Dictionary<EntryKind, decimal> byKind = inMonth.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));
        return Result<Statement>.Ok(new Statement(accountId, year, month, opening, balance, credits, debits, lines, byKind));
    }

    public static string Render(Statement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Statement {statement.Year}-{statement.Month:D2}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Opening balance {statement.Opening:N2}");
        foreach (StatementLine line in statement.Lines)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{line.Date:yyyy-MM-dd} {line.Description,-30} {line.Amount,12:N2} {line.Balance,12:N2}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Closing balance {statement.Closing:N2}");
        return text.ToString();
    }

    private static DateOnly DateOf(LedgerEntry entry) => DateOnly.FromDateTime(entry.BookedAt.UtcDateTime);
}
