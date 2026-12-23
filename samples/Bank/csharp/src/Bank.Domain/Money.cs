using System.Globalization;

namespace Bank.Domain;

/// <summary>An amount in one currency.</summary>
public readonly record struct Money(decimal Amount, string Currency)
{
    public static Money Zero(string currency) => new(0m, currency);

    public bool IsZero => Amount == 0m;

    public bool IsNegative => Amount < 0m;

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static bool operator >(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount > right.Amount;
    }

    public static bool operator <(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount < right.Amount;
    }

    public static bool operator >=(Money left, Money right) => !(left < right);

    public static bool operator <=(Money left, Money right) => !(left > right);

    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    public Money Round() => new(Math.Round(Amount, Currencies.DecimalPlaces(Currency), MidpointRounding.ToEven), Currency);

    public Money Negate() => new(-Amount, Currency);

    public Money Abs() => Amount < 0m ? Negate() : this;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Amount.ToString("N" + Currencies.DecimalPlaces(Currency), CultureInfo.InvariantCulture)} {Currency}");

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (!string.Equals(left.Currency, right.Currency, StringComparison.Ordinal))
        {
            throw new CurrencyMismatchException(left.Currency, right.Currency);
        }
    }
}

/// <summary>Thrown when amounts in different currencies are combined.</summary>
public sealed class CurrencyMismatchException(string left, string right)
    : DomainException($"Cannot combine {left} and {right}.");
