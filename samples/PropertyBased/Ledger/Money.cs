namespace Ledger;

/// <summary>An amount in a currency. The note is for people and takes no part in equality.</summary>
public sealed class Money(long cents, string currency, string note = "") : IEquatable<Money>, IComparable<Money>
{
    public long Cents { get; } = cents;

    public string Currency { get; } = currency;

    public string Note { get; } = note;

    public Money Minus(Money other) => new(Cents - other.Cents, Currency);

    public Money Plus(Money other) => new(Cents + other.Cents, Currency);

    public int CompareTo(Money? other) => other is null ? 1 : Cents.CompareTo(other.Cents);

    public bool Equals(Money? other) => other is not null && Cents == other.Cents && Currency == other.Currency;

    public override bool Equals(object? obj) => Equals(obj as Money);

    public override int GetHashCode() => HashCode.Combine(Cents, Currency);
}
