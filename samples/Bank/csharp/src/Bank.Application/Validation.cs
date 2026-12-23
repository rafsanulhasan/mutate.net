using Bank.Domain;

namespace Bank.Application;

/// <summary>A list of rules over a request; each broken rule is an error with a code.</summary>
public abstract class Validator<T>
{
    private readonly List<(Func<T, bool> Rule, Error Error)> _rules = [];

    protected void RuleFor(Func<T, bool> rule, string code, string message) => _rules.Add((rule, new Error(code, message)));

    public IReadOnlyList<Error> Validate(T request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<Error>();
        foreach ((Func<T, bool> rule, Error error) in _rules)
        {
            if (!rule(request))
            {
                errors.Add(error);
            }
        }

        return errors;
    }

    public bool IsValid(T request) => Validate(request).Count == 0;
}

/// <summary>A request for a product.</summary>
public sealed record ProductRequest(Guid CustomerId, decimal Amount, int TermMonths, string Currency, string? Purpose = null);

/// <summary>Signals a scoring product weighs.</summary>
public sealed record RiskSignals(decimal Amount, bool CountryMismatch, bool NewDevice, int RecentAttempts, int AccountAgeDays);

public enum Decision
{
    Approve,
    Review,
    Block,
}
