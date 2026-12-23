namespace Bank.Domain

open System
open System.Globalization

/// Thrown when amounts in different currencies are combined.
[<Sealed>]
type CurrencyMismatchException(left: string, right: string) =
    inherit DomainException($"Cannot combine {left} and {right}.")

/// An amount in one currency. Amounts in different currencies are not equal, and cannot be ordered.
[<Struct; CustomEquality; CustomComparison>]
type Money =
    {
        Amount: decimal
        Currency: string
    }

    static member private EnsureSameCurrency(left, right) =
        if left.Currency <> right.Currency then
            raise (CurrencyMismatchException(left.Currency, right.Currency))

    static member Zero currency = { Amount = 0m; Currency = currency }

    member this.IsZero = this.Amount = 0m

    member this.IsNegative = this.Amount < 0m

    static member (+)(left, right) =
        Money.EnsureSameCurrency(left, right)

        { left with
            Amount = left.Amount + right.Amount
        }

    static member (-)(left, right) =
        Money.EnsureSameCurrency(left, right)

        { left with
            Amount = left.Amount - right.Amount
        }

    static member (~-)(money: Money) = { money with Amount = -money.Amount }

    static member (*)(money, factor: decimal) =
        { money with
            Amount = money.Amount * factor
        }

    member this.Round() =
        let places = Currencies.decimalPlaces this.Currency

        {
            Amount = Math.Round(this.Amount, places, MidpointRounding.ToEven)
            Currency = this.Currency
        }

    static member Abs(money: Money) =
        if money.Amount < 0m then -money else money

    override this.ToString() =
        let format = "N" + string (Currencies.decimalPlaces this.Currency)
        $"{this.Amount.ToString(format, CultureInfo.InvariantCulture)} {this.Currency}"

    override this.Equals other =
        match other with
        | :? Money as money -> this.Amount = money.Amount && this.Currency = money.Currency
        | _ -> false

    override this.GetHashCode() =
        HashCode.Combine(this.Amount, this.Currency)

    interface IComparable<Money> with
        member this.CompareTo other =
            Money.EnsureSameCurrency(this, other)
            compare this.Amount other.Amount

    interface IComparable with
        member this.CompareTo other =
            match other with
            | :? Money as money -> (this :> IComparable<Money>).CompareTo money
            | _ -> invalidArg (nameof other) "Money compares with money only."
