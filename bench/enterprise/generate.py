#!/usr/bin/env python3
"""Writes a synthetic "enterprise" banking solution to benchmark mutate.net (and Stryker.NET) on code that looks like
a real line-of-business app rather than a calculator.

    python3 bench/enterprise/generate.py [target]     (default: bench/enterprise/Bank)

The output is deterministic and checked in, so it can be opened and run as is; rerun this script after changing it.
What it holds:

- Bank.Domain: records and value objects (Money, Customer, Account, LedgerEntry), enums, product policies with static
  tables (static initializers), a Result type.
- Bank.Application: twelve product modules (deposit, lending and scoring flavours), each with a request record, a
  validator, a calculator, a service (async, LINQ, repositories through interfaces) and a mapper; account, transfer,
  statement, customer and month-end services; DI registration (Microsoft.Extensions.DependencyInjection).
- Bank.Infrastructure: in-memory repositories (with an optional simulated latency), a clock and exchange rates.
- Bank.Application.Tests: 368 xUnit v3 tests on Microsoft.Testing.Platform: theories, unit tests, integration
  tests through the DI container with a shared collection fixture, slower tests (simulated I/O latency, 50-200 ms)
  and end-to-end month-end tests that reach most of the code.
- Bank.Domain.Tests: 88 tests on the domain project.

Benchmark target: Bank.Application with Bank.Application.Tests (see docs/performance.md).
"""
import os
import sys
from decimal import Decimal as D, ROUND_HALF_EVEN

HERE = os.path.dirname(os.path.abspath(__file__))
TARGET = os.path.abspath(sys.argv[1]) if len(sys.argv) > 1 else os.path.join(HERE, "Bank")

FILES = {}


def emit(path, text):
    FILES[path] = text.lstrip("\n")


def fill(template, **values):
    for key, value in values.items():
        template = template.replace("@@" + key + "@@", str(value))
    return template


def r2(value):
    return value.quantize(D("0.01"), rounding=ROUND_HALF_EVEN)


def dec(value):
    """A decimal literal for C#."""
    return f"{value}m"


# ---------------------------------------------------------------------------------------------------------------------
# Modules. Flavour A: deposit products (interest and fees). B: lending (amortization, APR, affordability). C: scoring.
MODULES = [
    dict(name="Savings", flavour="A", base=D("0.0150"), t1=D("5000"), t2=D("50000"), b1=D("0.0040"), b2=D("0.0090"), cap=D("0.0300"),
         fee=D("4.00"), minbal=D("1000"), free=5, pertx=D("0.25"), feecap=D("15.00"), minage=18, maxage=120, countries=["NL", "BE", "DE", "FR"], maxamt=D("1000000"), minterm=0, maxterm=0),
    dict(name="Checking", flavour="A", base=D("0.0010"), t1=D("2500"), t2=D("25000"), b1=D("0.0005"), b2=D("0.0015"), cap=D("0.0050"),
         fee=D("7.50"), minbal=D("500"), free=20, pertx=D("0.10"), feecap=D("25.00"), minage=16, maxage=120, countries=["NL", "BE", "DE", "FR", "LU"], maxamt=D("250000"), minterm=0, maxterm=0),
    dict(name="TermDeposit", flavour="A", base=D("0.0250"), t1=D("10000"), t2=D("100000"), b1=D("0.0025"), b2=D("0.0050"), cap=D("0.0400"),
         fee=D("0.00"), minbal=D("0"), free=0, pertx=D("5.00"), feecap=D("50.00"), minage=18, maxage=99, countries=["NL", "BE"], maxamt=D("2000000"), minterm=3, maxterm=120),
    dict(name="Rewards", flavour="A", base=D("0.0050"), t1=D("1000"), t2=D("10000"), b1=D("0.0020"), b2=D("0.0035"), cap=D("0.0100"),
         fee=D("2.00"), minbal=D("250"), free=10, pertx=D("0.05"), feecap=D("6.00"), minage=18, maxage=120, countries=["NL", "DE"], maxamt=D("100000"), minterm=0, maxterm=0),
    dict(name="Mortgage", flavour="B", base=D("0.0390"), long=240, minapr=D("0.0250"), maxapr=D("0.0900"), ratio=D("0.35"),
         minage=21, maxage=75, countries=["NL", "BE", "DE"], maxamt=D("1500000"), minterm=60, maxterm=360),
    dict(name="PersonalLoan", flavour="B", base=D("0.0690"), long=60, minapr=D("0.0450"), maxapr=D("0.1600"), ratio=D("0.25"),
         minage=18, maxage=80, countries=["NL", "BE", "DE", "FR"], maxamt=D("75000"), minterm=6, maxterm=96),
    dict(name="CarLoan", flavour="B", base=D("0.0550"), long=48, minapr=D("0.0350"), maxapr=D("0.1200"), ratio=D("0.20"),
         minage=18, maxage=80, countries=["NL", "DE"], maxamt=D("120000"), minterm=12, maxterm=84),
    dict(name="CreditCard", flavour="B", base=D("0.1490"), long=24, minapr=D("0.0990"), maxapr=D("0.2490"), ratio=D("0.10"),
         minage=18, maxage=120, countries=["NL", "BE", "DE", "FR", "LU"], maxamt=D("25000"), minterm=1, maxterm=36),
    dict(name="Payments", flavour="C", high=D("10000"), medium=D("2500"), reviewat=40, block=70, rate=D("0.0015"), minfee=D("0.50"), maxfee=D("25.00"), intl=D("2.50"),
         minage=16, maxage=120, countries=["NL", "BE", "DE", "FR", "LU", "IT"], maxamt=D("500000"), minterm=0, maxterm=0),
    dict(name="Fraud", flavour="C", high=D("5000"), medium=D("1000"), reviewat=35, block=65, rate=D("0.0000"), minfee=D("0.00"), maxfee=D("0.00"), intl=D("0.00"),
         minage=0, maxage=150, countries=["NL", "BE", "DE", "FR", "LU", "IT", "ES"], maxamt=D("10000000"), minterm=0, maxterm=0),
    dict(name="ForeignExchange", flavour="C", high=D("20000"), medium=D("5000"), reviewat=45, block=80, rate=D("0.0040"), minfee=D("1.00"), maxfee=D("75.00"), intl=D("5.00"),
         minage=18, maxage=120, countries=["NL", "BE", "DE", "FR"], maxamt=D("1000000"), minterm=0, maxterm=0),
    dict(name="Compliance", flavour="C", high=D("15000"), medium=D("3000"), reviewat=30, block=60, rate=D("0.0010"), minfee=D("0.00"), maxfee=D("10.00"), intl=D("1.00"),
         minage=0, maxage=150, countries=["NL", "BE", "DE", "FR", "LU"], maxamt=D("10000000"), minterm=0, maxterm=0),
]

# ---------------------------------------------------------------------------------------------------------------------
# Python mirrors of the calculators, for the expected values in the tests.


def a_rate(m, balance, tenure):
    rate = m["base"]
    if balance >= m["t2"]:
        rate += m["b2"]
    elif balance >= m["t1"]:
        rate += m["b1"]
    if tenure > 24:
        rate += D("0.0025")
    return min(rate, m["cap"])


def a_interest(m, balance, tenure):
    if balance <= 0:
        return D("0")
    return r2(balance * a_rate(m, balance, tenure) / D(12))


def a_fee(m, balance, tx):
    fee = m["fee"] if balance < m["minbal"] else D("0")
    extra = max(0, tx - m["free"])
    fee += extra * m["pertx"]
    return min(fee, m["feecap"])


def b_apr(m, risk, months):
    adj = {"Low": D("0"), "Medium": D("0.015"), "High": D("0.04")}.get(risk, D("0.08"))
    apr = m["base"] + adj
    if months > m["long"]:
        apr += D("0.005")
    return max(m["minapr"], min(apr, m["maxapr"]))


def b_payment(principal, months, rate):
    if principal <= 0 or months <= 0:
        return D("0")
    if rate == 0:
        return r2(principal / months)
    r = rate / D(12)
    factor = D(1)
    for _ in range(months):
        factor *= D(1) + r
    return r2(principal * r * factor / (factor - D(1)))


def c_score(m, amount, mismatch, newdevice, attempts, age):
    score = 0
    if amount > m["high"]:
        score += 30
    elif amount > m["medium"]:
        score += 15
    if mismatch:
        score += 25
    if newdevice:
        score += 10
    score += min(attempts * 5, 20)
    if age < 30:
        score += 15
    return max(0, min(score, 100))


def c_decision(m, score):
    return "Block" if score >= m["block"] else "Review" if score >= m["reviewat"] else "Approve"


def c_fee(m, amount, intl):
    fee = max(m["minfee"], r2(amount * m["rate"]))
    if intl:
        fee += m["intl"]
    return min(fee, m["maxfee"])


# ---------------------------------------------------------------------------------------------------------------------
# Build files.

emit("Directory.Build.props", """
<Project>
  <!-- A benchmark input, not part of mutate.net: it does not inherit the tool's build settings. -->
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
</Project>
""")
emit("Directory.Packages.props", """
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>
</Project>
""")
emit("global.json", """
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
""")
emit("Bank.slnx", """
<Solution>
  <Folder Name="/src/">
    <Project Path="src/Bank.Domain/Bank.Domain.csproj" />
    <Project Path="src/Bank.Application/Bank.Application.csproj" />
    <Project Path="src/Bank.Infrastructure/Bank.Infrastructure.csproj" />
  </Folder>
  <Folder Name="/tests/">
    <Project Path="tests/Bank.Application.Tests/Bank.Application.Tests.csproj" />
    <Project Path="tests/Bank.Domain.Tests/Bank.Domain.Tests.csproj" />
  </Folder>
</Solution>
""")
emit("src/Bank.Domain/Bank.Domain.csproj", """
<Project Sdk="Microsoft.NET.Sdk">
</Project>
""")
emit("src/Bank.Application/Bank.Application.csproj", """
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.10" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\\Bank.Domain\\Bank.Domain.csproj" />
  </ItemGroup>
</Project>
""")
emit("src/Bank.Infrastructure/Bank.Infrastructure.csproj", """
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="10.0.10" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\\Bank.Application\\Bank.Application.csproj" />
  </ItemGroup>
</Project>
""")
TEST_CSPROJ = """
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3.mtp-v2" Version="4.0.4" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.10" />
    <Using Include="Xunit" />
  </ItemGroup>
  <ItemGroup>
@@REFS@@
  </ItemGroup>
</Project>
"""
emit("tests/Bank.Application.Tests/Bank.Application.Tests.csproj", fill(TEST_CSPROJ, REFS="""    <ProjectReference Include="..\\..\\src\\Bank.Application\\Bank.Application.csproj" />
    <ProjectReference Include="..\\..\\src\\Bank.Infrastructure\\Bank.Infrastructure.csproj" />"""))
emit("tests/Bank.Domain.Tests/Bank.Domain.Tests.csproj", fill(TEST_CSPROJ, REFS="""    <ProjectReference Include="..\\..\\src\\Bank.Domain\\Bank.Domain.csproj" />"""))

# ---------------------------------------------------------------------------------------------------------------------
# Domain.

emit("src/Bank.Domain/Money.cs", """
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
""")

emit("src/Bank.Domain/Currencies.cs", """
namespace Bank.Domain;

/// <summary>The currencies the bank holds accounts in.</summary>
public static class Currencies
{
    private static readonly Dictionary<string, int> Places = new(StringComparer.Ordinal)
    {
        ["EUR"] = 2,
        ["USD"] = 2,
        ["GBP"] = 2,
        ["CHF"] = 2,
        ["JPY"] = 0,
        ["SEK"] = 2,
    };

    public const string Default = "EUR";

    public static bool IsSupported(string? code) => code is not null && Places.ContainsKey(code);

    public static int DecimalPlaces(string code) => Places.TryGetValue(code, out int places) ? places : 2;

    public static IReadOnlyCollection<string> All => Places.Keys;
}
""")

emit("src/Bank.Domain/DomainException.cs", """
namespace Bank.Domain;

/// <summary>A broken business rule.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Thrown when an account cannot cover a debit.</summary>
public sealed class InsufficientFundsException(Guid account, decimal requested, decimal available)
    : DomainException($"Account {account} has {available} available, {requested} requested.")
{
    public decimal Requested { get; } = requested;

    public decimal Available { get; } = available;
}

/// <summary>Thrown when an operation needs an account that is not open.</summary>
public sealed class AccountNotOpenException(Guid account, AccountStatus status)
    : DomainException($"Account {account} is {status}.");
""")

emit("src/Bank.Domain/Result.cs", """
namespace Bank.Domain;

/// <summary>A validation or business error, by code.</summary>
public sealed record Error(string Code, string Message)
{
    public static Error NotFound(string what) => new($"{what}.notFound", $"{what} was not found.");
}

/// <summary>The outcome of an operation that can fail on business rules.</summary>
public sealed class Result<T>
{
    private Result(T? value, IReadOnlyList<Error> errors)
    {
        Value = value;
        Errors = errors;
    }

    public T? Value { get; }

    public IReadOnlyList<Error> Errors { get; }

    public bool IsSuccess => Errors.Count == 0;

    public static Result<T> Ok(T value) => new(value, []);

    public static Result<T> Fail(params Error[] errors) => new(default, errors);

    public static Result<T> Fail(IReadOnlyList<Error> errors) => new(default, errors);

    public Result<TOut> Map<TOut>(Func<T, TOut> map) => IsSuccess ? Result<TOut>.Ok(map(Value!)) : Result<TOut>.Fail(Errors);

    public bool HasError(string code) => Errors.Any(e => e.Code == code);
}
""")

emit("src/Bank.Domain/Customers.cs", """
namespace Bank.Domain;

public enum RiskRating
{
    Low,
    Medium,
    High,
    Prohibited,
}

public enum Segment
{
    Retail,
    Premier,
    Business,
}

public enum ProductTier
{
    Bronze,
    Silver,
    Gold,
}

/// <summary>A customer of the bank.</summary>
public sealed record Customer(Guid Id, string Name, DateOnly DateOfBirth, string Country, RiskRating Risk, Segment Segment, decimal MonthlyIncome)
{
    public int AgeOn(DateOnly today)
    {
        int age = today.Year - DateOfBirth.Year;
        if (DateOfBirth > today.AddYears(-age))
        {
            age--;
        }

        return age;
    }

    public bool IsAdultOn(DateOnly today) => AgeOn(today) >= 18;

    public string DisplayName => Segment == Segment.Business ? $"{Name} (business)" : Name;
}
""")

emit("src/Bank.Domain/Accounts.cs", """
namespace Bank.Domain;

public enum AccountStatus
{
    Open,
    Frozen,
    Closed,
}

public enum EntryKind
{
    Deposit,
    Withdrawal,
    TransferIn,
    TransferOut,
    Interest,
    Fee,
    Payment,
}

/// <summary>One booking on an account.</summary>
public sealed record LedgerEntry(Guid Id, Guid AccountId, decimal Amount, string Currency, EntryKind Kind, DateTimeOffset BookedAt, string Description)
{
    public bool IsCredit => Kind is EntryKind.Deposit or EntryKind.TransferIn or EntryKind.Interest;

    public decimal SignedAmount => IsCredit ? Amount : -Amount;
}

/// <summary>An account, with its balance and status.</summary>
public sealed class Account(Guid id, Guid customerId, string product, string currency, DateOnly openedOn, decimal overdraftLimit = 0m)
{
    public Guid Id { get; } = id;

    public Guid CustomerId { get; } = customerId;

    public string Product { get; } = product;

    public string Currency { get; } = currency;

    public DateOnly OpenedOn { get; } = openedOn;

    public decimal OverdraftLimit { get; private set; } = overdraftLimit;

    public decimal Balance { get; private set; }

    public AccountStatus Status { get; private set; } = AccountStatus.Open;

    public decimal Available => Balance + OverdraftLimit;

    public void Credit(decimal amount)
    {
        EnsureOpen();
        if (amount <= 0m)
        {
            throw new DomainException("A credit must be positive.");
        }

        Balance += amount;
    }

    public void Debit(decimal amount)
    {
        EnsureOpen();
        if (amount <= 0m)
        {
            throw new DomainException("A debit must be positive.");
        }

        if (amount > Available)
        {
            throw new InsufficientFundsException(Id, amount, Available);
        }

        Balance -= amount;
    }

    public void Freeze()
    {
        if (Status == AccountStatus.Closed)
        {
            throw new AccountNotOpenException(Id, Status);
        }

        Status = AccountStatus.Frozen;
    }

    public void Unfreeze()
    {
        if (Status == AccountStatus.Frozen)
        {
            Status = AccountStatus.Open;
        }
    }

    public void Close()
    {
        if (Balance != 0m)
        {
            throw new DomainException($"Account {Id} still holds {Balance}.");
        }

        Status = AccountStatus.Closed;
    }

    public void ChangeOverdraft(decimal limit)
    {
        if (limit < 0m)
        {
            throw new DomainException("An overdraft limit cannot be negative.");
        }

        if (Balance < -limit)
        {
            throw new DomainException("The balance is below the new limit.");
        }

        OverdraftLimit = limit;
    }

    private void EnsureOpen()
    {
        if (Status != AccountStatus.Open)
        {
            throw new AccountNotOpenException(Id, Status);
        }
    }
}
""")

emit("src/Bank.Domain/Iban.cs", """
using System.Numerics;
using System.Text;

namespace Bank.Domain;

/// <summary>Builds and checks account numbers in IBAN form.</summary>
public static class Iban
{
    public static string For(string country, string bank, long number)
    {
        string bban = bank.ToUpperInvariant() + number.ToString("D10", System.Globalization.CultureInfo.InvariantCulture);
        int check = 98 - Mod97(bban + country.ToUpperInvariant() + "00");
        return $"{country.ToUpperInvariant()}{check:D2}{bban}";
    }

    public static bool IsValid(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban))
        {
            return false;
        }

        string compact = iban.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        if (compact.Length < 15 || compact.Length > 34)
        {
            return false;
        }

        if (!compact.All(char.IsLetterOrDigit))
        {
            return false;
        }

        return Mod97(compact[4..] + compact[..4]) == 1;
    }

    private static int Mod97(string text)
    {
        var digits = new StringBuilder();
        foreach (char c in text)
        {
            digits.Append(char.IsLetter(c) ? (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture) : c.ToString());
        }

        return (int)(BigInteger.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture) % 97);
    }
}
""")

POLICY = """
namespace Bank.Domain.Products;

/// <summary>Who may hold a @@M@@ product, and on which terms.</summary>
public static class @@M@@Policy
{
    private static readonly string[] AllowedCountries = [@@COUNTRIES@@];

    public const int MinAge = @@MINAGE@@;

    public const int MaxAge = @@MAXAGE@@;

    public static bool IsEligible(Customer customer, DateOnly today)
    {
        int age = customer.AgeOn(today);
        if (age < MinAge || age > MaxAge)
        {
            return false;
        }

        if (customer.Risk == RiskRating.Prohibited)
        {
            return false;
        }

        return AllowedCountries.Contains(customer.Country);
    }

    public static ProductTier TierFor(Customer customer, decimal amount) => customer.Segment switch
    {
        Segment.Premier when amount >= @@GOLD@@ => ProductTier.Gold,
        Segment.Premier => ProductTier.Silver,
        Segment.Business => amount >= @@BGOLD@@ ? ProductTier.Gold : ProductTier.Silver,
        _ => amount >= @@SILVER@@ ? ProductTier.Silver : ProductTier.Bronze,
    };

    public static decimal TierDiscount(ProductTier tier) => tier switch
    {
        ProductTier.Gold => 0.0100m,
        ProductTier.Silver => 0.0050m,
        _ => 0m,
    };

    public static bool NeedsManualReview(Customer customer, decimal amount) =>
        customer.Risk == RiskRating.High || (customer.Risk == RiskRating.Medium && amount > @@REVIEW@@);
}
"""
for i, m in enumerate(MODULES):
    gold = D(10000) * (i % 4 + 1)
    m["gold"], m["bgold"], m["silver"], m["review"] = gold, gold * 2, gold / 4, gold * 3
    emit(f"src/Bank.Domain/Products/{m['name']}Policy.cs", fill(POLICY, M=m["name"], COUNTRIES=", ".join(f'"{c}"' for c in m["countries"]),
                                                               MINAGE=m["minage"], MAXAGE=m["maxage"], GOLD=dec(gold), BGOLD=dec(gold * 2),
                                                               SILVER=dec(gold / 4), REVIEW=dec(gold * 3)))

# ---------------------------------------------------------------------------------------------------------------------
# Application: shared pieces.

emit("src/Bank.Application/Abstractions.cs", """
using Bank.Domain;

namespace Bank.Application;

public interface IClock
{
    DateTimeOffset Now { get; }

    DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
}

public interface ICustomerRepository
{
    Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Customer customer, CancellationToken cancellationToken = default);

    Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Customer>> AllAsync(CancellationToken cancellationToken = default);
}

public interface IAccountRepository
{
    Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Account account, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Account>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Account>> AllAsync(CancellationToken cancellationToken = default);
}

public interface ILedger
{
    Task PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LedgerEntry>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken = default);
}

public interface INotificationSender
{
    Task SendAsync(Guid customerId, string template, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default);
}

public interface IExchangeRates
{
    Task<decimal?> RateAsync(string from, string to, CancellationToken cancellationToken = default);
}

/// <summary>A product held by a customer, kept by the product's own repository.</summary>
public sealed record ProductContract(Guid Id, Guid CustomerId, Guid AccountId, string Product, decimal Amount, int TermMonths, decimal Rate, ProductTier Tier, DateOnly StartsOn)
{
    public DateOnly EndsOn => TermMonths == 0 ? DateOnly.MaxValue : StartsOn.AddMonths(TermMonths);

    public bool IsActiveOn(DateOnly day) => day >= StartsOn && day < EndsOn;
}

public interface IContractRepository
{
    string Product { get; }

    Task AddAsync(ProductContract contract, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductContract>> AllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductContract>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);
}

/// <summary>A product that takes part in month-end processing.</summary>
public interface IMonthEndParticipant
{
    string Product { get; }

    Task<MonthEndResult> ApplyMonthEndAsync(DateOnly monthEnd, CancellationToken cancellationToken = default);
}

public sealed record MonthEndResult(string Product, int Contracts, decimal Credited, decimal Charged)
{
    public decimal Net => Credited - Charged;
}
""")

emit("src/Bank.Application/Validation.cs", """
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
""")

# ---------------------------------------------------------------------------------------------------------------------
# Application: per-module files.

VALIDATOR = """
using Bank.Domain;

namespace Bank.Application.@@M@@;

public sealed class @@M@@Validator : Validator<ProductRequest>
{
    public const decimal MaxAmount = @@MAXAMT@@;

    public const int MinTerm = @@MINTERM@@;

    public const int MaxTerm = @@MAXTERM@@;

    public @@M@@Validator()
    {
        RuleFor(r => r.CustomerId != Guid.Empty, "customer.required", "A customer is required.");
        RuleFor(r => r.Amount > 0m, "amount.positive", "The amount must be positive.");
        RuleFor(r => r.Amount <= MaxAmount, "amount.max", $"The amount may not exceed {MaxAmount}.");
        RuleFor(r => r.TermMonths >= MinTerm && r.TermMonths <= MaxTerm, "term.range", $"The term must be {MinTerm} to {MaxTerm} months.");
        RuleFor(r => Currencies.IsSupported(r.Currency), "currency.unsupported", "The currency is not supported.");
        RuleFor(r => r.Purpose is null || r.Purpose.Length <= 200, "purpose.length", "The purpose is too long.");
    }
}
"""

CALC_A = """
namespace Bank.Application.@@M@@;

/// <summary>Interest and fees of the @@M@@ product.</summary>
public sealed class @@M@@Calculator
{
    public const decimal BaseRate = @@BASE@@;
    public const decimal RateCap = @@CAP@@;
    public const decimal MonthlyFee = @@FEE@@;
    public const decimal MinimumBalance = @@MINBAL@@;
    public const int FreeTransactions = @@FREE@@;
    public const decimal PerTransactionFee = @@PERTX@@;
    public const decimal FeeCap = @@FEECAP@@;

    public decimal AnnualRate(decimal balance, int tenureMonths)
    {
        decimal rate = BaseRate;
        if (balance >= @@T2@@)
        {
            rate += @@B2@@;
        }
        else if (balance >= @@T1@@)
        {
            rate += @@B1@@;
        }

        if (tenureMonths > 24)
        {
            rate += 0.0025m;
        }

        return Math.Min(rate, RateCap);
    }

    public decimal MonthlyInterest(decimal balance, int tenureMonths)
    {
        if (balance <= 0m)
        {
            return 0m;
        }

        return Math.Round(balance * AnnualRate(balance, tenureMonths) / 12m, 2);
    }

    public decimal Fee(decimal balance, int transactions)
    {
        decimal fee = balance < MinimumBalance ? MonthlyFee : 0m;
        int extra = Math.Max(0, transactions - FreeTransactions);
        fee += extra * PerTransactionFee;
        return Math.Min(fee, FeeCap);
    }

    public decimal Project(decimal balance, int months, int tenureMonths)
    {
        decimal projected = balance;
        for (int month = 0; month < months; month++)
        {
            projected += MonthlyInterest(projected, tenureMonths + month) - Fee(projected, 0);
        }

        return Math.Round(projected, 2);
    }

    public IReadOnlyList<decimal> InterestSchedule(decimal balance, int months, int tenureMonths) =>
        Enumerable.Range(0, months).Select(m => MonthlyInterest(balance, tenureMonths + m)).ToList();
}
"""

CALC_B = """
namespace Bank.Application.@@M@@;

public sealed record AmortizationLine(int Month, decimal Payment, decimal Interest, decimal Principal, decimal Remaining);

/// <summary>Pricing and affordability of the @@M@@ product.</summary>
public sealed class @@M@@Calculator
{
    public const decimal BaseApr = @@BASE@@;
    public const decimal MinApr = @@MINAPR@@;
    public const decimal MaxApr = @@MAXAPR@@;
    public const int LongTermMonths = @@LONG@@;
    public const decimal MaxDebtRatio = @@RATIO@@;

    public decimal Apr(Bank.Domain.RiskRating risk, int months)
    {
        decimal apr = BaseApr + risk switch
        {
            Bank.Domain.RiskRating.Low => 0m,
            Bank.Domain.RiskRating.Medium => 0.015m,
            Bank.Domain.RiskRating.High => 0.04m,
            _ => 0.08m,
        };
        if (months > LongTermMonths)
        {
            apr += 0.005m;
        }

        return Math.Clamp(apr, MinApr, MaxApr);
    }

    public decimal MonthlyPayment(decimal principal, int months, decimal annualRate)
    {
        if (principal <= 0m || months <= 0)
        {
            return 0m;
        }

        if (annualRate == 0m)
        {
            return Math.Round(principal / months, 2);
        }

        decimal r = annualRate / 12m;
        decimal factor = 1m;
        for (int i = 0; i < months; i++)
        {
            factor *= 1m + r;
        }

        return Math.Round(principal * r * factor / (factor - 1m), 2);
    }

    public decimal TotalInterest(decimal principal, int months, decimal annualRate) =>
        (MonthlyPayment(principal, months, annualRate) * months) - principal;

    public bool IsAffordable(decimal payment, decimal monthlyIncome) =>
        monthlyIncome > 0m && payment / monthlyIncome <= MaxDebtRatio;

    public IReadOnlyList<AmortizationLine> Schedule(decimal principal, int months, decimal annualRate)
    {
        var lines = new List<AmortizationLine>(months);
        decimal payment = MonthlyPayment(principal, months, annualRate);
        decimal remaining = principal;
        for (int month = 1; month <= months; month++)
        {
            decimal interest = Math.Round(remaining * annualRate / 12m, 2);
            decimal part = month == months ? remaining : payment - interest;
            remaining -= part;
            lines.Add(new AmortizationLine(month, part + interest, interest, part, remaining));
        }

        return lines;
    }
}
"""

CALC_C = """
namespace Bank.Application.@@M@@;

/// <summary>Risk scoring and charges of the @@M@@ product.</summary>
public sealed class @@M@@Calculator
{
    public const decimal HighAmount = @@HIGH@@;
    public const decimal MediumAmount = @@MEDIUM@@;
    public const int ReviewAt = @@REVIEWAT@@;
    public const int BlockAt = @@BLOCK@@;
    public const decimal FeeRate = @@RATE@@;
    public const decimal MinimumFee = @@MINFEE@@;
    public const decimal MaximumFee = @@MAXFEE@@;
    public const decimal InternationalSurcharge = @@INTL@@;

    public int Score(RiskSignals signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        int score = 0;
        if (signals.Amount > HighAmount)
        {
            score += 30;
        }
        else if (signals.Amount > MediumAmount)
        {
            score += 15;
        }

        if (signals.CountryMismatch)
        {
            score += 25;
        }

        if (signals.NewDevice)
        {
            score += 10;
        }

        score += Math.Min(signals.RecentAttempts * 5, 20);
        if (signals.AccountAgeDays < 30)
        {
            score += 15;
        }

        return Math.Clamp(score, 0, 100);
    }

    public Decision Decide(int score) =>
        score >= BlockAt ? Decision.Block
        : score >= ReviewAt ? Decision.Review
        : Decision.Approve;

    public decimal Fee(decimal amount, bool international)
    {
        decimal fee = Math.Max(MinimumFee, Math.Round(amount * FeeRate, 2));
        if (international)
        {
            fee += InternationalSurcharge;
        }

        return Math.Min(fee, MaximumFee);
    }

    public IReadOnlyDictionary<Decision, int> Summarize(IEnumerable<RiskSignals> batch) =>
        batch.Select(s => Decide(Score(s)))
            .GroupBy(d => d)
            .ToDictionary(g => g.Key, g => g.Count());
}
"""

SERVICE_HEAD = """
using Bank.Domain;
using Bank.Domain.Products;

namespace Bank.Application.@@M@@;

public sealed record @@M@@Quote(Guid CustomerId, decimal Amount, int TermMonths, decimal Rate, decimal MonthlyAmount, ProductTier Tier, bool ManualReview);

/// <summary>Quotes, opens and services @@M@@ contracts.</summary>
public sealed class @@M@@Service(
    ICustomerRepository customers,
    IAccountRepository accounts,
    ILedger ledger,
    IEnumerable<IContractRepository> stores,
    @@M@@Calculator calculator,
    @@M@@Validator validator,
    INotificationSender notifications,
    IClock clock) : IMonthEndParticipant
{
    public const string ProductCode = "@@CODE@@";

    private readonly IContractRepository _store = stores.Single(s => s.Product == ProductCode);

    public string Product => ProductCode;

    public async Task<Result<@@M@@Quote>> QuoteAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Error> errors = validator.Validate(request);
        if (errors.Count > 0)
        {
            return Result<@@M@@Quote>.Fail(errors);
        }

        Customer? customer = await customers.GetAsync(request.CustomerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<@@M@@Quote>.Fail(Error.NotFound("customer"));
        }

        if (!@@M@@Policy.IsEligible(customer, clock.Today))
        {
            return Result<@@M@@Quote>.Fail(new Error("customer.notEligible", "The customer may not hold this product."));
        }

        ProductTier tier = @@M@@Policy.TierFor(customer, request.Amount);
        bool review = @@M@@Policy.NeedsManualReview(customer, request.Amount);
@@QUOTE@@
    }

    public async Task<Result<ProductContract>> OpenAsync(ProductRequest request, CancellationToken cancellationToken = default)
    {
        Result<@@M@@Quote> quote = await QuoteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!quote.IsSuccess)
        {
            return Result<ProductContract>.Fail(quote.Errors);
        }

        @@M@@Quote q = quote.Value!;
        if (q.ManualReview)
        {
            return Result<ProductContract>.Fail(new Error("review.required", "The request needs a manual review."));
        }

        var account = new Account(Guid.NewGuid(), request.CustomerId, ProductCode, request.Currency, clock.Today);
        await accounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
@@OPEN@@
        var contract = new ProductContract(Guid.NewGuid(), request.CustomerId, account.Id, ProductCode, request.Amount, request.TermMonths, q.Rate, q.Tier, clock.Today);
        await _store.AddAsync(contract, cancellationToken).ConfigureAwait(false);
        await notifications.SendAsync(
            request.CustomerId,
            "@@CODE@@.opened",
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
            int tenure = ((monthEnd.Year - contract.StartsOn.Year) * 12) + monthEnd.Month - contract.StartsOn.Month;
@@MONTHEND@@
        }

        return new MonthEndResult(ProductCode, count, credited, charged);
    }

    private async Task PostAsync(Account account, decimal amount, EntryKind kind, string description, CancellationToken cancellationToken)
    {
        if (amount <= 0m)
        {
            return;
        }

        if (kind is EntryKind.Deposit or EntryKind.Interest or EntryKind.TransferIn)
        {
            account.Credit(amount);
        }
        else
        {
            account.Debit(Math.Min(amount, Math.Max(0m, account.Available)));
        }

        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, amount, account.Currency, kind, clock.Now, description), cancellationToken).ConfigureAwait(false);
    }
}
"""

QUOTE_A = """        decimal rate = calculator.AnnualRate(request.Amount, request.TermMonths) + (@@M@@Policy.TierDiscount(tier) / 4m);
        decimal monthly = calculator.MonthlyInterest(request.Amount, request.TermMonths);
        return Result<@@M@@Quote>.Ok(new @@M@@Quote(customer.Id, request.Amount, request.TermMonths, rate, monthly, tier, review));"""
OPEN_A = """        await PostAsync(account, request.Amount, EntryKind.Deposit, "Opening deposit", cancellationToken).ConfigureAwait(false);"""
MONTHEND_A = """            decimal interest = calculator.MonthlyInterest(account.Balance, tenure);
            IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
            int transactions = entries.Count(e => e.Kind is EntryKind.Withdrawal or EntryKind.TransferOut or EntryKind.Payment);
            decimal fee = calculator.Fee(account.Balance, transactions);
            await PostAsync(account, interest, EntryKind.Interest, "Monthly interest", cancellationToken).ConfigureAwait(false);
            await PostAsync(account, fee, EntryKind.Fee, "Monthly fee", cancellationToken).ConfigureAwait(false);
            credited += interest;
            charged += fee;"""

QUOTE_B = """        decimal apr = calculator.Apr(customer.Risk, request.TermMonths) - @@M@@Policy.TierDiscount(tier);
        decimal payment = calculator.MonthlyPayment(request.Amount, request.TermMonths, apr);
        if (!calculator.IsAffordable(payment, customer.MonthlyIncome))
        {
            return Result<@@M@@Quote>.Fail(new Error("loan.unaffordable", $"A payment of {payment} is too high for the income."));
        }

        return Result<@@M@@Quote>.Ok(new @@M@@Quote(customer.Id, request.Amount, request.TermMonths, apr, payment, tier, review));"""
OPEN_B = """        account.ChangeOverdraft(request.Amount);
        await PostAsync(account, request.Amount, EntryKind.Payment, "Loan disbursement", cancellationToken).ConfigureAwait(false);"""
MONTHEND_B = """            decimal payment = calculator.MonthlyPayment(contract.Amount, contract.TermMonths, contract.Rate);
            decimal interest = Math.Round(Math.Max(0m, -account.Balance) * contract.Rate / 12m, 2);
            await PostAsync(account, payment, EntryKind.Deposit, "Instalment received", cancellationToken).ConfigureAwait(false);
            await PostAsync(account, interest, EntryKind.Fee, "Loan interest", cancellationToken).ConfigureAwait(false);
            credited += payment;
            charged += interest;"""

QUOTE_C = """        IReadOnlyList<Account> held = await accounts.ByCustomerAsync(customer.Id, cancellationToken).ConfigureAwait(false);
        int ageDays = held.Count == 0 ? 0 : held.Max(a => clock.Today.DayNumber - a.OpenedOn.DayNumber);
        var signals = new RiskSignals(request.Amount, customer.Country != "NL", held.Count == 0, 0, ageDays);
        int score = calculator.Score(signals);
        Decision decision = calculator.Decide(score);
        if (decision == Decision.Block)
        {
            return Result<@@M@@Quote>.Fail(new Error("risk.blocked", $"Blocked with a score of {score}."));
        }

        decimal fee = calculator.Fee(request.Amount, customer.Country != "NL");
        return Result<@@M@@Quote>.Ok(new @@M@@Quote(customer.Id, request.Amount, request.TermMonths, score / 100m, fee, tier, review || decision == Decision.Review));"""
OPEN_C = """        await PostAsync(account, request.Amount, EntryKind.Deposit, "Funding", cancellationToken).ConfigureAwait(false);
        await PostAsync(account, q.MonthlyAmount, EntryKind.Fee, "Set-up charge", cancellationToken).ConfigureAwait(false);"""
MONTHEND_C = """            IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(account.Id, cancellationToken).ConfigureAwait(false);
            decimal volume = entries.Where(e => !e.IsCredit && e.Kind != EntryKind.Fee).Sum(e => e.Amount);
            decimal fee = calculator.Fee(volume, false);
            if (volume > 0m)
            {
                await PostAsync(account, fee, EntryKind.Fee, "Monthly service charge", cancellationToken).ConfigureAwait(false);
                charged += fee;
            }"""

MAPPER = """
using System.Globalization;
using Bank.Domain;

namespace Bank.Application.@@M@@;

public sealed record @@M@@View(string Reference, string Amount, string Rate, string Tier, string Term, string Status);

public static class @@M@@Mapper
{
    public static @@M@@View ToView(ProductContract contract, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(contract);
        string term = contract.TermMonths switch
        {
            0 => "open-ended",
            1 => "1 month",
            < 12 => $"{contract.TermMonths} months",
            _ when contract.TermMonths % 12 == 0 => $"{contract.TermMonths / 12} years",
            _ => $"{contract.TermMonths / 12} years {contract.TermMonths % 12} months",
        };
        string status = contract.IsActiveOn(today) ? "active" : today < contract.StartsOn ? "pending" : "ended";
        return new @@M@@View(
            $"@@CODE@@-{contract.Id.ToString("N", CultureInfo.InvariantCulture)[..8].ToUpperInvariant()}",
            contract.Amount.ToString("N2", CultureInfo.InvariantCulture),
            contract.Rate.ToString("P2", CultureInfo.InvariantCulture),
            contract.Tier.ToString().ToLowerInvariant(),
            term,
            status);
    }

    public static IReadOnlyList<@@M@@View> ToViews(IEnumerable<ProductContract> contracts, DateOnly today) =>
        contracts.OrderByDescending(c => c.Amount).ThenBy(c => c.StartsOn).Select(c => ToView(c, today)).ToList();
}
"""

for m in MODULES:
    name = m["name"]
    m["code"] = name[:3].upper() + str(len(name))
    common = dict(M=name, CODE=m["code"])
    emit(f"src/Bank.Application/{name}/{name}Validator.cs", fill(VALIDATOR, **common, MAXAMT=dec(m["maxamt"]), MINTERM=m["minterm"], MAXTERM=m["maxterm"]))
    if m["flavour"] == "A":
        calc = fill(CALC_A, **common, BASE=dec(m["base"]), CAP=dec(m["cap"]), FEE=dec(m["fee"]), MINBAL=dec(m["minbal"]), FREE=m["free"],
                    PERTX=dec(m["pertx"]), FEECAP=dec(m["feecap"]), T1=dec(m["t1"]), T2=dec(m["t2"]), B1=dec(m["b1"]), B2=dec(m["b2"]))
        quote, open_, monthend = QUOTE_A, OPEN_A, MONTHEND_A
    elif m["flavour"] == "B":
        calc = fill(CALC_B, **common, BASE=dec(m["base"]), MINAPR=dec(m["minapr"]), MAXAPR=dec(m["maxapr"]), LONG=m["long"], RATIO=dec(m["ratio"]))
        quote, open_, monthend = QUOTE_B, OPEN_B, MONTHEND_B
    else:
        calc = fill(CALC_C, **common, HIGH=dec(m["high"]), MEDIUM=dec(m["medium"]), REVIEWAT=m["reviewat"],
                    BLOCK=m["block"], RATE=dec(m["rate"]), MINFEE=dec(m["minfee"]), MAXFEE=dec(m["maxfee"]), INTL=dec(m["intl"]))
        quote, open_, monthend = QUOTE_C, OPEN_C, MONTHEND_C
    emit(f"src/Bank.Application/{name}/{name}Calculator.cs", calc)
    emit(f"src/Bank.Application/{name}/{name}Service.cs",
         fill(fill(SERVICE_HEAD, QUOTE=quote, OPEN=open_, MONTHEND=monthend), **common))
    emit(f"src/Bank.Application/{name}/{name}Mapper.cs", fill(MAPPER, **common))

# ---------------------------------------------------------------------------------------------------------------------
# Application: core services.

emit("src/Bank.Application/Accounts/AccountService.cs", """
using Bank.Domain;

namespace Bank.Application.Accounts;

public sealed record AccountSummary(Guid Id, string Product, string Currency, decimal Balance, decimal Available, AccountStatus Status);

/// <summary>Opens accounts and books deposits and withdrawals.</summary>
public sealed class AccountService(ICustomerRepository customers, IAccountRepository accounts, ILedger ledger, IClock clock)
{
    public const decimal DailyWithdrawalLimit = 5000m;

    public async Task<Result<Account>> OpenAsync(Guid customerId, string product, string currency, decimal overdraft = 0m, CancellationToken cancellationToken = default)
    {
        Customer? customer = await customers.GetAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return Result<Account>.Fail(Error.NotFound("customer"));
        }

        if (!Currencies.IsSupported(currency))
        {
            return Result<Account>.Fail(new Error("currency.unsupported", $"{currency} is not supported."));
        }

        if (overdraft > 0m && (customer.Risk >= RiskRating.High || !customer.IsAdultOn(clock.Today)))
        {
            return Result<Account>.Fail(new Error("overdraft.notAllowed", "No overdraft for this customer."));
        }

        IReadOnlyList<Account> existing = await accounts.ByCustomerAsync(customerId, cancellationToken).ConfigureAwait(false);
        if (existing.Count(a => a.Status != AccountStatus.Closed) >= 10)
        {
            return Result<Account>.Fail(new Error("account.tooMany", "A customer may hold at most 10 open accounts."));
        }

        var account = new Account(Guid.NewGuid(), customerId, product, currency, clock.Today, overdraft);
        await accounts.AddAsync(account, cancellationToken).ConfigureAwait(false);
        return Result<Account>.Ok(account);
    }

    public async Task<Result<decimal>> DepositAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
        {
            return Result<decimal>.Fail(new Error("amount.positive", "The amount must be positive."));
        }

        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<decimal>.Fail(Error.NotFound("account"));
        }

        if (account.Status != AccountStatus.Open)
        {
            return Result<decimal>.Fail(new Error("account.notOpen", $"The account is {account.Status}."));
        }

        account.Credit(amount);
        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, amount, account.Currency, EntryKind.Deposit, clock.Now, description), cancellationToken).ConfigureAwait(false);
        return Result<decimal>.Ok(account.Balance);
    }

    public async Task<Result<decimal>> WithdrawAsync(Guid accountId, decimal amount, string description, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
        {
            return Result<decimal>.Fail(new Error("amount.positive", "The amount must be positive."));
        }

        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<decimal>.Fail(Error.NotFound("account"));
        }

        if (account.Status != AccountStatus.Open)
        {
            return Result<decimal>.Fail(new Error("account.notOpen", $"The account is {account.Status}."));
        }

        IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        decimal today = entries
            .Where(e => e.Kind == EntryKind.Withdrawal && DateOnly.FromDateTime(e.BookedAt.UtcDateTime) == clock.Today)
            .Sum(e => e.Amount);
        if (today + amount > DailyWithdrawalLimit)
        {
            return Result<decimal>.Fail(new Error("limit.daily", $"The daily limit of {DailyWithdrawalLimit} would be exceeded."));
        }

        if (amount > account.Available)
        {
            return Result<decimal>.Fail(new Error("funds.insufficient", $"Only {account.Available} is available."));
        }

        account.Debit(amount);
        await ledger.PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, amount, account.Currency, EntryKind.Withdrawal, clock.Now, description), cancellationToken).ConfigureAwait(false);
        return Result<decimal>.Ok(account.Balance);
    }

    public async Task<IReadOnlyList<AccountSummary>> SummariesAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Account> held = await accounts.ByCustomerAsync(customerId, cancellationToken).ConfigureAwait(false);
        return held
            .Where(a => a.Status != AccountStatus.Closed)
            .OrderBy(a => a.Product, StringComparer.Ordinal)
            .ThenByDescending(a => a.Balance)
            .Select(a => new AccountSummary(a.Id, a.Product, a.Currency, a.Balance, a.Available, a.Status))
            .ToList();
    }

    public async Task<Result<bool>> CloseAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return Result<bool>.Fail(Error.NotFound("account"));
        }

        if (account.Balance != 0m)
        {
            return Result<bool>.Fail(new Error("account.notEmpty", "Empty the account before closing it."));
        }

        account.Close();
        return Result<bool>.Ok(true);
    }
}
""")

emit("src/Bank.Application/Transfers/TransferService.cs", """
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
""")

emit("src/Bank.Application/Statements/StatementService.cs", """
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
""")

emit("src/Bank.Application/Customers/CustomerService.cs", """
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
""")

emit("src/Bank.Application/MonthEnd/MonthEndProcessor.cs", """
using Bank.Domain;

namespace Bank.Application.MonthEnd;

public sealed record MonthEndReport(DateOnly MonthEnd, IReadOnlyList<MonthEndResult> Products, TimeSpan Duration)
{
    public decimal TotalCredited => Products.Sum(p => p.Credited);

    public decimal TotalCharged => Products.Sum(p => p.Charged);

    public int Contracts => Products.Sum(p => p.Contracts);

    public MonthEndResult? Largest => Products.OrderByDescending(p => Math.Abs(p.Net)).FirstOrDefault();
}

/// <summary>Runs month-end processing over every product, one after the other.</summary>
public sealed class MonthEndProcessor(IEnumerable<IMonthEndParticipant> participants, IClock clock)
{
    public async Task<MonthEndReport> RunAsync(DateOnly monthEnd, CancellationToken cancellationToken = default)
    {
        if (monthEnd.AddDays(1).Day != 1)
        {
            throw new ArgumentException("Month-end processing runs on the last day of a month.", nameof(monthEnd));
        }

        DateTimeOffset started = clock.Now;
        var results = new List<MonthEndResult>();
        foreach (IMonthEndParticipant participant in participants.OrderBy(p => p.Product, StringComparer.Ordinal))
        {
            results.Add(await participant.ApplyMonthEndAsync(monthEnd, cancellationToken).ConfigureAwait(false));
        }

        return new MonthEndReport(monthEnd, results, clock.Now - started);
    }

    public static DateOnly LastDayOf(int year, int month) => new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);
}
""")

emit("src/Bank.Application/Reporting/ReportingService.cs", """
using Bank.Domain;

namespace Bank.Application.Reporting;

public sealed record ExposureLine(string Product, int Contracts, decimal Amount, decimal AverageRate);

/// <summary>Portfolio figures across products, for management reports.</summary>
public sealed class ReportingService(IEnumerable<IContractRepository> stores, ICustomerRepository customers, IClock clock)
{
    public async Task<IReadOnlyList<ExposureLine>> ExposureAsync(CancellationToken cancellationToken = default)
    {
        var lines = new List<ExposureLine>();
        foreach (IContractRepository store in stores.OrderBy(s => s.Product, StringComparer.Ordinal))
        {
            IReadOnlyList<ProductContract> active = [.. (await store.AllAsync(cancellationToken).ConfigureAwait(false)).Where(c => c.IsActiveOn(clock.Today))];
            if (active.Count == 0)
            {
                continue;
            }

            decimal amount = active.Sum(c => c.Amount);
            decimal weighted = amount == 0m ? 0m : active.Sum(c => c.Rate * c.Amount) / amount;
            lines.Add(new ExposureLine(store.Product, active.Count, amount, Math.Round(weighted, 4)));
        }

        return lines;
    }

    public async Task<IReadOnlyDictionary<RiskRating, decimal>> ExposureByRiskAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Customer> all = await customers.AllAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, RiskRating> risk = all.ToDictionary(c => c.Id, c => c.Risk);
        var totals = new Dictionary<RiskRating, decimal>();
        foreach (IContractRepository store in stores)
        {
            foreach (ProductContract contract in await store.AllAsync(cancellationToken).ConfigureAwait(false))
            {
                RiskRating rating = risk.TryGetValue(contract.CustomerId, out RiskRating r) ? r : RiskRating.High;
                totals[rating] = totals.GetValueOrDefault(rating) + contract.Amount;
            }
        }

        return totals;
    }

    public async Task<IReadOnlyList<(Guid Customer, decimal Amount)>> TopCustomersAsync(int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var amounts = new Dictionary<Guid, decimal>();
        foreach (IContractRepository store in stores)
        {
            foreach (ProductContract contract in await store.AllAsync(cancellationToken).ConfigureAwait(false))
            {
                amounts[contract.CustomerId] = amounts.GetValueOrDefault(contract.CustomerId) + contract.Amount;
            }
        }

        return [.. amounts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(count).Select(p => (p.Key, p.Value))];
    }
}
""")

registrations = "\n".join(
    f"        services.AddSingleton<{m['name']}.{m['name']}Calculator>();\n"
    f"        services.AddSingleton<{m['name']}.{m['name']}Validator>();\n"
    f"        services.AddScoped<{m['name']}.{m['name']}Service>();\n"
    f"        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<{m['name']}.{m['name']}Service>());"
    for m in MODULES)
emit("src/Bank.Application/DependencyInjection.cs", fill("""
using Microsoft.Extensions.DependencyInjection;

namespace Bank.Application;

public static class DependencyInjection
{
    /// <summary>The product codes, one contract store each.</summary>
    public static IReadOnlyList<string> ProductCodes { get; } = [@@CODES@@];

    public static IServiceCollection AddBankApplication(this IServiceCollection services)
    {
        services.AddScoped<Accounts.AccountService>();
        services.AddScoped<Transfers.TransferService>();
        services.AddScoped<Statements.StatementService>();
        services.AddSingleton<Customers.RegisterCustomerValidator>();
        services.AddScoped<Customers.CustomerService>();
        services.AddScoped<MonthEnd.MonthEndProcessor>();
        services.AddScoped<Reporting.ReportingService>();
@@REGS@@
        return services;
    }
}
""", CODES=", ".join(f'"{m["code"]}"' for m in MODULES), REGS=registrations))

# ---------------------------------------------------------------------------------------------------------------------
# Infrastructure.

emit("src/Bank.Infrastructure/InfrastructureOptions.cs", """
namespace Bank.Infrastructure;

/// <summary>How the in-memory infrastructure behaves.</summary>
public sealed class InfrastructureOptions
{
    /// <summary>A delay on every repository call, standing in for a database round trip.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.Zero;

    /// <summary>The fixed "now" of the clock; null uses the system clock.</summary>
    public DateTimeOffset? FixedNow { get; set; }
}
""")

emit("src/Bank.Infrastructure/Stores.cs", """
using System.Collections.Concurrent;
using Bank.Application;
using Bank.Domain;

namespace Bank.Infrastructure;

/// <summary>A thread-safe in-memory table with an optional simulated latency.</summary>
public abstract class InMemoryStore<T>(InfrastructureOptions options)
    where T : class
{
    private readonly ConcurrentDictionary<Guid, T> _items = new();

    protected async Task DelayAsync(CancellationToken cancellationToken)
    {
        if (options.Latency > TimeSpan.Zero)
        {
            await Task.Delay(options.Latency, cancellationToken).ConfigureAwait(false);
        }
    }

    protected async Task<T?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return _items.TryGetValue(id, out T? item) ? item : null;
    }

    protected async Task PutAsync(Guid id, T item, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        _items[id] = item;
    }

    protected async Task<IReadOnlyList<T>> WhereAsync(Func<T, bool> predicate, CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken).ConfigureAwait(false);
        return [.. _items.Values.Where(predicate)];
    }
}

public sealed class InMemoryCustomerRepository(InfrastructureOptions options) : InMemoryStore<Customer>(options), ICustomerRepository
{
    public Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default) => FindAsync(id, cancellationToken);

    public Task AddAsync(Customer customer, CancellationToken cancellationToken = default) => PutAsync(customer.Id, customer, cancellationToken);

    public Task UpdateAsync(Customer customer, CancellationToken cancellationToken = default) => PutAsync(customer.Id, customer, cancellationToken);

    public Task<IReadOnlyList<Customer>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);
}

public sealed class InMemoryAccountRepository(InfrastructureOptions options) : InMemoryStore<Account>(options), IAccountRepository
{
    public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken = default) => FindAsync(id, cancellationToken);

    public Task AddAsync(Account account, CancellationToken cancellationToken = default) => PutAsync(account.Id, account, cancellationToken);

    public Task<IReadOnlyList<Account>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        WhereAsync(a => a.CustomerId == customerId, cancellationToken);

    public Task<IReadOnlyList<Account>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);
}

public sealed class InMemoryLedger(InfrastructureOptions options) : InMemoryStore<LedgerEntry>(options), ILedger
{
    public Task PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default) => PutAsync(entry.Id, entry, cancellationToken);

    public async Task<IReadOnlyList<LedgerEntry>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        [.. (await WhereAsync(e => e.AccountId == accountId, cancellationToken).ConfigureAwait(false)).OrderBy(e => e.BookedAt)];
}

public sealed class InMemoryContractRepository(string product, InfrastructureOptions options) : InMemoryStore<ProductContract>(options), IContractRepository
{
    public string Product { get; } = product;

    public Task AddAsync(ProductContract contract, CancellationToken cancellationToken = default) => PutAsync(contract.Id, contract, cancellationToken);

    public Task<IReadOnlyList<ProductContract>> AllAsync(CancellationToken cancellationToken = default) => WhereAsync(_ => true, cancellationToken);

    public Task<IReadOnlyList<ProductContract>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        WhereAsync(c => c.CustomerId == customerId, cancellationToken);
}

/// <summary>Keeps sent notifications, so tests and the back office can read them.</summary>
public sealed class InMemoryNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<(Guid Customer, string Template, IReadOnlyDictionary<string, string> Values)> _sent = new();

    public IReadOnlyList<(Guid Customer, string Template, IReadOnlyDictionary<string, string> Values)> Sent => [.. _sent];

    public Task SendAsync(Guid customerId, string template, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        _sent.Enqueue((customerId, template, values));
        return Task.CompletedTask;
    }
}

public sealed class StaticExchangeRates : IExchangeRates
{
    private static readonly Dictionary<(string, string), decimal> ToEuro = new()
    {
        [("USD", "EUR")] = 0.92m,
        [("GBP", "EUR")] = 1.17m,
        [("CHF", "EUR")] = 1.05m,
        [("SEK", "EUR")] = 0.087m,
        [("JPY", "EUR")] = 0.0061m,
    };

    public Task<decimal?> RateAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        if (from == to)
        {
            return Task.FromResult<decimal?>(1m);
        }

        decimal? rate = (from, to) switch
        {
            (_, "EUR") when ToEuro.TryGetValue((from, to), out decimal r) => r,
            ("EUR", _) when ToEuro.TryGetValue((to, "EUR"), out decimal r) => Math.Round(1m / r, 6),
            _ when ToEuro.TryGetValue((from, "EUR"), out decimal a) && ToEuro.TryGetValue((to, "EUR"), out decimal b) => Math.Round(a / b, 6),
            _ => null,
        };
        return Task.FromResult(rate);
    }
}

public sealed class Clock(InfrastructureOptions options) : IClock
{
    public DateTimeOffset Now => options.FixedNow ?? DateTimeOffset.UtcNow;
}
""")

emit("src/Bank.Infrastructure/DependencyInjection.cs", """
using Bank.Application;
using Microsoft.Extensions.DependencyInjection;

namespace Bank.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBankInfrastructure(this IServiceCollection services, Action<InfrastructureOptions>? configure = null)
    {
        var options = new InfrastructureOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.AddSingleton<IClock, Clock>();
        services.AddSingleton<ICustomerRepository, InMemoryCustomerRepository>();
        services.AddSingleton<IAccountRepository, InMemoryAccountRepository>();
        services.AddSingleton<ILedger, InMemoryLedger>();
        services.AddSingleton<InMemoryNotificationSender>();
        services.AddSingleton<INotificationSender>(sp => sp.GetRequiredService<InMemoryNotificationSender>());
        services.AddSingleton<IExchangeRates, StaticExchangeRates>();
        foreach (string product in Bank.Application.DependencyInjection.ProductCodes)
        {
            services.AddSingleton<IContractRepository>(sp => new InMemoryContractRepository(product, sp.GetRequiredService<InfrastructureOptions>()));
        }

        return services;
    }
}
""")

# ---------------------------------------------------------------------------------------------------------------------
# Tests: Bank.Application.Tests.


def s(value):
    return format(value, "f")


def amount_and_term(m):
    if m["flavour"] == "A":
        return D("2000"), (12 if m["maxterm"] else 0)
    if m["flavour"] == "B":
        return D("2000"), max(m["minterm"], min(36, m["maxterm"]))
    return D("500"), 0


emit("tests/Bank.Application.Tests/GlobalUsings.cs", """
global using Bank.Application;
global using Bank.Application.Customers;
global using Bank.Domain;
global using Bank.Infrastructure;
global using Microsoft.Extensions.DependencyInjection;
""")

emit("tests/Bank.Application.Tests/Fixtures.cs", """
namespace Bank.Application.Tests;

/// <summary>A service provider over the in-memory infrastructure, seeded with a small book of customers and products.</summary>
public class BankFixture : IAsyncLifetime
{
    public static readonly DateTimeOffset Now = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly TimeSpan _latency;

    public BankFixture()
        : this(TimeSpan.Zero)
    {
    }

    protected BankFixture(TimeSpan latency) => _latency = latency;

    public ServiceProvider Provider { get; private set; } = null!;

    public InMemoryNotificationSender Notifications => Provider.GetRequiredService<InMemoryNotificationSender>();

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddBankApplication().AddBankInfrastructure(o =>
        {
            o.Latency = _latency;
            o.FixedNow = Now;
        });
        Provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await SeedAsync();
    }

    public async ValueTask DisposeAsync() => await Provider.DisposeAsync();

    public async Task<Customer> NewCustomerAsync(string country = "NL", Segment segment = Segment.Retail, decimal income = 4000m, int birthYear = 1985)
    {
        await using AsyncServiceScope scope = Provider.CreateAsyncScope();
        string name = "Customer " + Guid.NewGuid().ToString("N")[..8];
        Result<Customer> result = await scope.ServiceProvider.GetRequiredService<CustomerService>()
            .RegisterAsync(new RegisterCustomer(name, new DateOnly(birthYear, 3, 1), country, segment, income), Token);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value!;
    }

    public T Get<T>(AsyncServiceScope scope)
        where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    protected virtual async Task SeedAsync()
    {
        for (int i = 0; i < 6; i++)
        {
            Customer customer = await NewCustomerAsync(segment: i % 3 == 0 ? Segment.Premier : Segment.Retail, income: 3000m + (i * 500m));
            await using AsyncServiceScope scope = Provider.CreateAsyncScope();
            Result<ProductContract> savings = await Get<Bank.Application.Savings.SavingsService>(scope).OpenAsync(new ProductRequest(customer.Id, 1500m + (i * 1000m), 0, "EUR"), Token);
            Assert.True(savings.IsSuccess, string.Join(", ", savings.Errors.Select(e => e.Code)));
            Result<ProductContract> payments = await Get<Bank.Application.Payments.PaymentsService>(scope).OpenAsync(new ProductRequest(customer.Id, 250m, 0, "EUR"), Token);
            Assert.True(payments.IsSuccess, string.Join(", ", payments.Errors.Select(e => e.Code)));
        }
    }
}

/// <summary>The same, with a database-like delay on every repository call: integration tests of 50 to 200 ms.</summary>
public sealed class SlowBankFixture() : BankFixture(TimeSpan.FromMilliseconds(12))
{
    protected override Task SeedAsync() => Task.CompletedTask;
}

/// <summary>For end-to-end tests that open every product: a short delay, as against a local database.</summary>
public sealed class EndToEndFixture() : BankFixture(TimeSpan.FromMilliseconds(2));

[CollectionDefinition("Bank")]
public sealed class BankCollection : ICollectionFixture<BankFixture>;
""")

for m in MODULES:
    name, f = m["name"], m["flavour"]
    amount, term = amount_and_term(m)
    ns = f"Bank.Application.Tests.{name}"
    calc_ns = f"Bank.Application.{name}"
    common = dict(M=name, NS=ns, CNS=calc_ns, CODE=m["code"], AMOUNT=s(amount) + "m", TERM=term)

    # Calculator tests.
    if f == "A":
        rate_rows = [(m["t1"] - 1, 0), (m["t1"], 12), (m["t2"], 30), (m["t2"] * 2, 36)]
        interest_rows = [(D(0), 0), (m["t1"] + 500, 0), (m["t2"] + 1000, 30)]
        fee_rows = [(m["minbal"] - 1, m["free"] + 3), (m["minbal"], m["free"]), (m["minbal"] + 10, m["free"] + 1000)]
        projected = m["t1"]
        for month in range(12):
            projected += a_interest(m, projected, month) - a_fee(m, projected, 0)
        body = fill("""
    [Theory]
@@RATE_ROWS@@
    public void Annual_rate_follows_the_balance_tiers(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.AnnualRate(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
@@INTEREST_ROWS@@
    public void Monthly_interest_is_rounded_to_cents(string balance, int tenure, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.MonthlyInterest(decimal.Parse(balance, CultureInfo.InvariantCulture), tenure));

    [Theory]
@@FEE_ROWS@@
    public void Fee_charges_low_balances_and_extra_transactions_up_to_the_cap(string balance, int transactions, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(balance, CultureInfo.InvariantCulture), transactions));

    [Fact]
    public void Projection_compounds_interest_less_fees() =>
        Assert.Equal(@@PROJECTED@@m, _calculator.Project(@@T1@@m, 12, 0));

    [Fact]
    public void Interest_schedule_has_a_line_per_month()
    {
        IReadOnlyList<decimal> schedule = _calculator.InterestSchedule(@@T2@@m, 3, 23);
        Assert.Equal(3, schedule.Count);
        Assert.Equal(@@FIRST@@m, schedule[0]);
        Assert.True(schedule[2] >= schedule[0]);
    }
""", RATE_ROWS="\n".join(f'    [InlineData("{s(b)}", {t}, "{s(a_rate(m, b, t))}")]' for b, t in rate_rows),
            INTEREST_ROWS="\n".join(f'    [InlineData("{s(b)}", {t}, "{s(a_interest(m, b, t))}")]' for b, t in interest_rows),
            FEE_ROWS="\n".join(f'    [InlineData("{s(b)}", {t}, "{s(a_fee(m, b, t))}")]' for b, t in fee_rows),
            PROJECTED=s(r2(projected)), T1=s(m["t1"]), T2=s(m["t2"]), FIRST=s(a_interest(m, m["t2"], 23)))
    elif f == "B":
        apr_rows = [("Low", 12), ("Medium", m["long"] + 1), ("High", m["long"]), ("Prohibited", m["long"] + 12)]
        pay_rows = [(D("10000"), 12, D("0.05")), (D("250000"), 240, D("0.04")), (D("5000"), 36, D("0.12"))]
        body = fill("""
    [Theory]
@@APR_ROWS@@
    public void Apr_adds_risk_and_long_term_margins_within_bounds(RiskRating risk, int months, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Apr(risk, months));

    [Theory]
@@PAY_ROWS@@
    public void Monthly_payment_amortizes_the_principal(string principal, int months, string rate, string expected)
    {
        decimal want = decimal.Parse(expected, CultureInfo.InvariantCulture);
        Assert.InRange(_calculator.MonthlyPayment(decimal.Parse(principal, CultureInfo.InvariantCulture), months, decimal.Parse(rate, CultureInfo.InvariantCulture)), want - 0.02m, want + 0.02m);
    }

    [Fact]
    public void Zero_rate_splits_the_principal_evenly() => Assert.Equal(100m, _calculator.MonthlyPayment(1200m, 12, 0m));

    [Fact]
    public void Nothing_to_pay_without_principal_or_term()
    {
        Assert.Equal(0m, _calculator.MonthlyPayment(0m, 12, 0.05m));
        Assert.Equal(0m, _calculator.MonthlyPayment(1000m, 0, 0.05m));
    }

    [Theory]
    [InlineData("100", "4000", true)]
    [InlineData("@@UNAFFORDABLE@@", "4000", false)]
    public void Affordability_compares_the_payment_with_income(string payment, string income, bool expected) =>
        Assert.Equal(expected, _calculator.IsAffordable(decimal.Parse(payment, CultureInfo.InvariantCulture), decimal.Parse(income, CultureInfo.InvariantCulture)));

    [Fact]
    public void Schedule_pays_off_the_loan()
    {
        IReadOnlyList<AmortizationLine> lines = _calculator.Schedule(6000m, 24, 0.06m);
        Assert.Equal(24, lines.Count);
        Assert.Equal(0m, lines[^1].Remaining);
        Assert.Equal(30m, lines[0].Interest);
        Assert.Equal(6000m, lines.Sum(l => l.Principal));
    }
""", APR_ROWS="\n".join(f'    [InlineData(RiskRating.{r}, {mo}, "{s(b_apr(m, r, mo))}")]' for r, mo in apr_rows),
            PAY_ROWS="\n".join(f'    [InlineData("{s(p)}", {mo}, "{s(r)}", "{s(b_payment(p, mo, r))}")]' for p, mo, r in pay_rows),
            UNAFFORDABLE=s(D(4000) * m["ratio"] + D("0.01")))
    else:
        score_rows = [(D("100"), False, False, 0, 400), (m["medium"] + 1, True, False, 1, 400), (m["high"] + 1, True, True, 2, 10),
                      (m["high"] + 1, True, True, 9, 1), (m["medium"], False, True, 0, 30)]
        fee_rows = [(D("100"), False), (D("100000"), True), (D("5000"), False)]
        body = fill("""
    [Theory]
@@SCORE_ROWS@@
    public void Score_weighs_the_signals(string amount, bool mismatch, bool newDevice, int attempts, int ageDays, int expected) =>
        Assert.Equal(expected, _calculator.Score(new RiskSignals(decimal.Parse(amount, CultureInfo.InvariantCulture), mismatch, newDevice, attempts, ageDays)));

    [Theory]
    [InlineData(@@BLOCK@@, Decision.Block)]
    [InlineData(@@REVIEW@@, Decision.Review)]
    [InlineData(@@BELOW@@, Decision.Approve)]
    public void Decision_follows_the_thresholds(int score, Decision expected) => Assert.Equal(expected, _calculator.Decide(score));

    [Theory]
@@FEE_ROWS@@
    public void Fee_has_a_floor_a_cap_and_a_surcharge(string amount, bool international, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), _calculator.Fee(decimal.Parse(amount, CultureInfo.InvariantCulture), international));

    [Fact]
    public void Summary_counts_decisions()
    {
        IReadOnlyDictionary<Decision, int> summary = _calculator.Summarize(
        [
            new RiskSignals(1m, false, false, 0, 400),
            new RiskSignals(1m, false, false, 0, 400),
            new RiskSignals(@@HIGH@@m + 1m, true, true, 9, 1),
        ]);
        Assert.Equal(2, summary[Decision.Approve]);
        Assert.Equal(1, summary[Decision.Block]);
        Assert.False(summary.ContainsKey(Decision.Review));
    }
""", SCORE_ROWS="\n".join(f'    [InlineData("{s(a)}", {str(mm).lower()}, {str(nd).lower()}, {at}, {age}, {c_score(m, a, mm, nd, at, age)})]' for a, mm, nd, at, age in score_rows),
            BLOCK=m["block"], REVIEW=m["reviewat"], BELOW=m["reviewat"] - 1,
            FEE_ROWS="\n".join(f'    [InlineData("{s(a)}", {str(i).lower()}, "{s(c_fee(m, a, i))}")]' for a, i in fee_rows),
            HIGH=s(m["high"]))
    emit(f"tests/Bank.Application.Tests/{name}/{name}CalculatorTests.cs", fill("""
using System.Globalization;
using @@CNS@@;

namespace @@NS@@;

public sealed class @@M@@CalculatorTests
{
    private readonly @@M@@Calculator _calculator = new();
@@BODY@@}
""", BODY=body, **common))

    # Validator tests.
    bad_term = m["maxterm"] + 1
    emit(f"tests/Bank.Application.Tests/{name}/{name}ValidatorTests.cs", fill("""
using @@CNS@@;

namespace @@NS@@;

public sealed class @@M@@ValidatorTests
{
    private readonly @@M@@Validator _validator = new();

    [Fact]
    public void A_complete_request_is_valid() =>
        Assert.Empty(_validator.Validate(new ProductRequest(Guid.NewGuid(), @@AMOUNT@@, @@TERM@@, "EUR")));

    [Theory]
    [InlineData("0", @@TERM@@, "EUR", "amount.positive")]
    [InlineData("@@OVER@@", @@TERM@@, "EUR", "amount.max")]
    [InlineData("100", @@BADTERM@@, "EUR", "term.range")]
    [InlineData("100", @@TERM@@, "XYZ", "currency.unsupported")]
    public void A_broken_rule_is_reported_by_code(string amount, int term, string currency, string code)
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.NewGuid(), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), term, currency));
        Assert.Equal(code, Assert.Single(errors).Code);
    }

    [Fact]
    public void Missing_customer_and_long_purpose_are_both_reported()
    {
        IReadOnlyList<Error> errors = _validator.Validate(new ProductRequest(Guid.Empty, @@AMOUNT@@, @@TERM@@, "EUR", new string('x', 201)));
        Assert.Equal(new[] { "customer.required", "purpose.length" }, errors.Select(e => e.Code));
    }
}
""", OVER=s(m["maxamt"] + 1), BADTERM=bad_term, **common))

    # Service tests (integration through DI, shared collection fixture).
    if f == "A":
        quote_check = f"""Assert.Equal({s(a_rate(m, amount, term))}m, quote.Value.Rate);
        Assert.Equal({s(a_interest(m, amount, term))}m, quote.Value.MonthlyAmount);"""
        balance = s(amount) + "m"
        month_end_check = f"""Assert.Equal({s(a_interest(m, amount, 0))}m, result.Credited);
        Assert.Equal({s(a_fee(m, amount, 0))}m, result.Charged);"""
    elif f == "B":
        apr = b_apr(m, "Low", term)
        pay = b_payment(amount, term, apr)
        quote_check = f"""Assert.Equal({s(apr)}m, quote.Value.Rate);
        Assert.InRange(quote.Value.MonthlyAmount, {s(pay - D('0.02'))}m, {s(pay + D('0.02'))}m);"""
        balance = "-" + s(amount) + "m"
        month_end_check = f"""Assert.InRange(result.Credited, {s(pay - D('0.02'))}m, {s(pay + D('0.02'))}m);
        Assert.True(result.Charged > 0m);"""
    else:
        fee = c_fee(m, amount, False)
        quote_check = f"""Assert.Equal(0.25m, quote.Value.Rate);
        Assert.Equal({s(fee)}m, quote.Value.MonthlyAmount);"""
        balance = s(amount - fee) + "m"
        month_end_check = """Assert.Equal(0m, result.Charged);
        Assert.Equal(0m, result.Credited);"""
    emit(f"tests/Bank.Application.Tests/{name}/{name}ServiceTests.cs", fill("""
using @@CNS@@;

namespace @@NS@@;

[Collection("Bank")]
public sealed class @@M@@ServiceTests(BankFixture fixture)
{
    private static ProductRequest Request(Guid customer, decimal amount = @@AMOUNT@@) => new(customer, amount, @@TERM@@, "EUR");

    [Fact]
    public async Task Quote_for_an_eligible_customer_succeeds()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<@@M@@Quote> quote = await fixture.Get<@@M@@Service>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.IsSuccess, string.Join(", ", quote.Errors.Select(e => e.Code)));
        Assert.Equal(@@AMOUNT@@, quote.Value!.Amount);
        Assert.Equal(ProductTier.Bronze, quote.Value.Tier);
        Assert.False(quote.Value.ManualReview);
        @@QUOTE_CHECK@@
    }

    [Fact]
    public async Task Quote_for_an_unknown_customer_fails()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<@@M@@Quote> quote = await fixture.Get<@@M@@Service>(scope).QuoteAsync(Request(Guid.NewGuid()), BankFixture.Token);
        Assert.True(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Quote_for_a_customer_outside_the_markets_is_refused()
    {
        Customer customer = await fixture.NewCustomerAsync(country: "PT");
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<@@M@@Quote> quote = await fixture.Get<@@M@@Service>(scope).QuoteAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(quote.HasError("customer.notEligible"));
    }

    [Fact]
    public async Task An_invalid_request_is_refused()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<@@M@@Quote> quote = await fixture.Get<@@M@@Service>(scope).QuoteAsync(Request(Guid.NewGuid(), 0m), BankFixture.Token);
        Assert.True(quote.HasError("amount.positive"));
        Assert.False(quote.HasError("customer.notFound"));
    }

    [Fact]
    public async Task Open_books_the_contract_and_notifies()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<ProductContract> opened = await fixture.Get<@@M@@Service>(scope).OpenAsync(Request(customer.Id), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        ProductContract contract = opened.Value!;
        Assert.Equal("@@CODE@@", contract.Product);
        Assert.Equal(new DateOnly(2026, 6, 15), contract.StartsOn);
        Account? account = await fixture.Get<IAccountRepository>(scope).GetAsync(contract.AccountId, BankFixture.Token);
        Assert.Equal(@@BALANCE@@, account!.Balance);
        Assert.Contains(fixture.Notifications.Sent, n => n.Customer == customer.Id && n.Template == "@@CODE@@.opened");
        IReadOnlyList<ProductContract> held = await fixture.Provider.GetServices<IContractRepository>().Single(s => s.Product == "@@CODE@@").ByCustomerAsync(customer.Id, BankFixture.Token);
        Assert.Single(held);
    }
}

public sealed class @@M@@MonthEndTests(SlowBankFixture fixture) : IClassFixture<SlowBankFixture>
{
    [Fact]
    public async Task Month_end_books_interest_and_fees_for_open_contracts()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        @@M@@Service service = fixture.Get<@@M@@Service>(scope);
        Result<ProductContract> opened = await service.OpenAsync(new ProductRequest(customer.Id, @@AMOUNT@@, @@TERM@@, "EUR"), BankFixture.Token);
        Assert.True(opened.IsSuccess, string.Join(", ", opened.Errors.Select(e => e.Code)));
        MonthEndResult result = await service.ApplyMonthEndAsync(new DateOnly(2026, 6, 30), BankFixture.Token);
        Assert.Equal(1, result.Contracts);
        @@MONTH_END_CHECK@@
    }
}
""", QUOTE_CHECK=quote_check, BALANCE=balance, MONTH_END_CHECK=month_end_check, **common))

    # Mapper tests.
    emit(f"tests/Bank.Application.Tests/{name}/{name}MapperTests.cs", fill("""
using @@CNS@@;

namespace @@NS@@;

public sealed class @@M@@MapperTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static ProductContract Contract(int term, DateOnly start, decimal amount = 1234.5m) =>
        new(Guid.Parse("0123456789abcdef0123456789abcdef"), Guid.NewGuid(), Guid.NewGuid(), "@@CODE@@", amount, term, 0.0425m, ProductTier.Silver, start);

    [Theory]
    [InlineData(0, "open-ended")]
    [InlineData(30, "2 years 6 months")]
    public void Term_is_written_out(int term, string expected) =>
        Assert.Equal(expected, @@M@@Mapper.ToView(Contract(term, Today), Today).Term);

    [Fact]
    public void View_shows_reference_amount_and_status()
    {
        @@M@@View view = @@M@@Mapper.ToView(Contract(12, Today.AddMonths(-13)), Today);
        Assert.Equal("@@CODE@@-01234567", view.Reference);
        Assert.Equal("1,234.50", view.Amount);
        Assert.Equal("silver", view.Tier);
        Assert.Equal("ended", view.Status);
        Assert.Equal("pending", @@M@@Mapper.ToView(Contract(12, Today.AddDays(1)), Today).Status);
        Assert.Equal(new[] { "2,000.00", "1,234.50" }, @@M@@Mapper.ToViews([Contract(0, Today), Contract(0, Today, 2000m)], Today).Select(v => v.Amount));
    }
}
""", **common))

emit("tests/Bank.Application.Tests/Core/AccountServiceTests.cs", """
using Bank.Application.Accounts;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class AccountServiceTests(BankFixture fixture)
{
    private async Task<(AsyncServiceScope Scope, AccountService Service, Account Account)> OpenAsync(decimal deposit = 0m, decimal overdraft = 0m)
    {
        Customer customer = await fixture.NewCustomerAsync();
        AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Result<Account> opened = await service.OpenAsync(customer.Id, "CUR", "EUR", overdraft, BankFixture.Token);
        Assert.True(opened.IsSuccess);
        if (deposit > 0m)
        {
            Assert.True((await service.DepositAsync(opened.Value!.Id, deposit, "salary", BankFixture.Token)).IsSuccess);
        }

        return (scope, service, opened.Value!);
    }

    [Fact]
    public async Task Open_refuses_unknown_customers_and_currencies()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Assert.True((await service.OpenAsync(Guid.NewGuid(), "CUR", "EUR", 0m, BankFixture.Token)).HasError("customer.notFound"));
        Assert.True((await service.OpenAsync(customer.Id, "CUR", "XYZ", 0m, BankFixture.Token)).HasError("currency.unsupported"));
    }

    [Fact]
    public async Task High_risk_customers_get_no_overdraft()
    {
        Customer customer = await fixture.NewCustomerAsync(country: "PT", segment: Segment.Business, income: 0m);
        Assert.Equal(RiskRating.High, customer.Risk);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<AccountService>(scope).OpenAsync(customer.Id, "CUR", "EUR", 500m, BankFixture.Token)).HasError("overdraft.notAllowed"));
    }

    [Fact]
    public async Task A_customer_holds_at_most_ten_open_accounts()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        for (int i = 0; i < 10; i++)
        {
            Assert.True((await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).IsSuccess);
        }

        Assert.True((await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).HasError("account.tooMany"));
    }

    [Fact]
    public async Task Deposit_and_withdraw_move_the_balance()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 1000m);
        await using (scope)
        {
            Result<decimal> after = await service.WithdrawAsync(account.Id, 250m, "rent", BankFixture.Token);
            Assert.Equal(750m, after.Value);
            Assert.Equal(750m, account.Balance);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Amounts_must_be_positive(string amount)
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync();
        await using (scope)
        {
            decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
            Assert.True((await service.DepositAsync(account.Id, value, "x", BankFixture.Token)).HasError("amount.positive"));
            Assert.True((await service.WithdrawAsync(account.Id, value, "x", BankFixture.Token)).HasError("amount.positive"));
        }
    }

    [Fact]
    public async Task Withdrawals_respect_the_daily_limit()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 9000m);
        await using (scope)
        {
            Assert.True((await service.WithdrawAsync(account.Id, 3000m, "a", BankFixture.Token)).IsSuccess);
            Assert.True((await service.WithdrawAsync(account.Id, 2000m, "b", BankFixture.Token)).IsSuccess);
            Assert.True((await service.WithdrawAsync(account.Id, 0.01m, "c", BankFixture.Token)).HasError("limit.daily"));
        }
    }

    [Fact]
    public async Task Withdrawals_cannot_exceed_balance_and_overdraft()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 100m, overdraft: 50m);
        await using (scope)
        {
            Assert.True((await service.WithdrawAsync(account.Id, 150.01m, "x", BankFixture.Token)).HasError("funds.insufficient"));
            Assert.Equal(-50m, (await service.WithdrawAsync(account.Id, 150m, "x", BankFixture.Token)).Value);
        }
    }

    [Fact]
    public async Task Frozen_accounts_take_no_bookings()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 100m);
        await using (scope)
        {
            account.Freeze();
            Assert.True((await service.DepositAsync(account.Id, 1m, "x", BankFixture.Token)).HasError("account.notOpen"));
            Assert.True((await service.WithdrawAsync(account.Id, 1m, "x", BankFixture.Token)).HasError("account.notOpen"));
            account.Unfreeze();
            Assert.True((await service.DepositAsync(account.Id, 1m, "x", BankFixture.Token)).IsSuccess);
        }
    }

    [Fact]
    public async Task Only_empty_accounts_close()
    {
        (AsyncServiceScope scope, AccountService service, Account account) = await OpenAsync(deposit: 10m);
        await using (scope)
        {
            Assert.True((await service.CloseAsync(account.Id, BankFixture.Token)).HasError("account.notEmpty"));
            await service.WithdrawAsync(account.Id, 10m, "x", BankFixture.Token);
            Assert.True((await service.CloseAsync(account.Id, BankFixture.Token)).IsSuccess);
            Assert.Equal(AccountStatus.Closed, account.Status);
            Assert.True((await service.CloseAsync(Guid.NewGuid(), BankFixture.Token)).HasError("account.notFound"));
        }
    }

    [Fact]
    public async Task Summaries_list_open_accounts_by_product_then_balance()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService service = fixture.Get<AccountService>(scope);
        Account a = (await service.OpenAsync(customer.Id, "SAV", "EUR", 0m, BankFixture.Token)).Value!;
        Account b = (await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        Account c = (await service.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        await service.DepositAsync(c.Id, 50m, "x", BankFixture.Token);
        await service.CloseAsync(a.Id, BankFixture.Token);
        IReadOnlyList<AccountSummary> summaries = await service.SummariesAsync(customer.Id, BankFixture.Token);
        Assert.Equal(new[] { c.Id, b.Id }, summaries.Select(s => s.Id));
    }
}
""")

emit("tests/Bank.Application.Tests/Core/TransferServiceTests.cs", """
using Bank.Application.Accounts;
using Bank.Application.Transfers;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class TransferServiceTests(BankFixture fixture)
{
    private async Task<(Account From, Account To)> AccountsAsync(string fromCurrency = "EUR", string toCurrency = "EUR", decimal balance = 1000m, string country = "NL", decimal income = 4000m)
    {
        Customer customer = await fixture.NewCustomerAsync(country: country, income: income);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService accounts = fixture.Get<AccountService>(scope);
        Account from = (await accounts.OpenAsync(customer.Id, "CUR", fromCurrency, 0m, BankFixture.Token)).Value!;
        Account to = (await accounts.OpenAsync(customer.Id, "CUR", toCurrency, 0m, BankFixture.Token)).Value!;
        if (balance > 0m)
        {
            await accounts.DepositAsync(from.Id, balance, "funding", BankFixture.Token);
        }

        return (from, to);
    }

    private async Task<Result<TransferReceipt>> TransferAsync(TransferRequest request)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        return await fixture.Get<TransferService>(scope).TransferAsync(request, BankFixture.Token);
    }

    [Fact]
    public async Task A_transfer_moves_the_amount()
    {
        (Account from, Account to) = await AccountsAsync();
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, 300m, "rent"));
        Assert.True(receipt.IsSuccess);
        Assert.Equal(700m, from.Balance);
        Assert.Equal(300m, to.Balance);
        Assert.Equal(0m, receipt.Value!.Fee);
        Assert.Equal(1m, receipt.Value.Rate);
    }

    [Fact]
    public async Task Instant_transfers_cost_a_fee()
    {
        (Account from, Account to) = await AccountsAsync();
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, 100m, "now", Instant: true));
        Assert.Equal(0.50m, receipt.Value!.Fee);
        Assert.Equal(899.50m, from.Balance);
    }

    [Theory]
    [InlineData("EUR", "USD", "1000", "1086.96", "2.50")]
    [InlineData("GBP", "EUR", "200", "234.00", "2.00")]
    [InlineData("EUR", "JPY", "100", "16393", "2.00")]
    public async Task Cross_currency_transfers_convert_and_charge(string fromCurrency, string toCurrency, string amount, string credited, string fee)
    {
        (Account from, Account to) = await AccountsAsync(fromCurrency, toCurrency, balance: 5000m);
        Result<TransferReceipt> receipt = await TransferAsync(new TransferRequest(from.Id, to.Id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), "fx"));
        Assert.True(receipt.IsSuccess, string.Join(", ", receipt.Errors.Select(e => e.Code)));
        Assert.Equal(decimal.Parse(credited, System.Globalization.CultureInfo.InvariantCulture), to.Balance);
        Assert.Equal(decimal.Parse(fee, System.Globalization.CultureInfo.InvariantCulture), receipt.Value!.Fee);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_reference_is_required(string reference)
    {
        (Account from, Account to) = await AccountsAsync(balance: 0m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 1m, reference))).HasError("reference.invalid"));
    }

    [Fact]
    public async Task Same_account_unknown_account_and_insufficient_funds_are_refused()
    {
        (Account from, Account to) = await AccountsAsync(balance: 50m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, from.Id, 1m, "x"))).HasError("transfer.sameAccount"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, Guid.NewGuid(), 1m, "x"))).HasError("account.notFound"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 50.01m, "x"))).HasError("funds.insufficient"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 0m, "x"))).HasError("amount.positive"));
    }

    [Fact]
    public async Task Large_transfers_of_high_risk_customers_need_review()
    {
        (Account from, Account to) = await AccountsAsync(balance: 20000m, country: "PT", income: 0m);
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 15000m, "big"))).HasError("transfer.review"));
        Assert.True((await TransferAsync(new TransferRequest(from.Id, to.Id, 14999m, "big"))).IsSuccess);
    }

    [Fact]
    public async Task A_batch_runs_instant_transfers_first_and_smallest_first()
    {
        (Account from, Account to) = await AccountsAsync(balance: 100m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        IReadOnlyList<Result<TransferReceipt>> results = await fixture.Get<TransferService>(scope).BatchAsync(
        [
            new TransferRequest(from.Id, to.Id, 60m, "a"),
            new TransferRequest(from.Id, to.Id, 30m, "b", Instant: true),
            new TransferRequest(from.Id, to.Id, 50m, "c"),
        ], BankFixture.Token);
        Assert.Equal(new[] { true, true, false }, results.Select(r => r.IsSuccess));
        Assert.Equal(19.50m, from.Balance);
    }
}
""")

emit("tests/Bank.Application.Tests/Core/StatementServiceTests.cs", """
using Bank.Application.Accounts;
using Bank.Application.Statements;

namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class StatementServiceTests(BankFixture fixture)
{
    [Fact]
    public async Task A_statement_totals_the_month()
    {
        Customer customer = await fixture.NewCustomerAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        AccountService accounts = fixture.Get<AccountService>(scope);
        Account account = (await accounts.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token)).Value!;
        await accounts.DepositAsync(account.Id, 500m, "salary", BankFixture.Token);
        await accounts.WithdrawAsync(account.Id, 120m, "groceries", BankFixture.Token);
        await accounts.DepositAsync(account.Id, 20m, "refund", BankFixture.Token);
        await fixture.Get<ILedger>(scope).PostAsync(new LedgerEntry(Guid.NewGuid(), account.Id, 100m, "EUR", EntryKind.Deposit, BankFixture.Now.AddMonths(-1), "earlier"), BankFixture.Token);

        Result<Statement> statement = await fixture.Get<StatementService>(scope).BuildAsync(account.Id, 2026, 6, BankFixture.Token);
        Statement s = statement.Value!;
        Assert.Equal(100m, s.Opening);
        Assert.Equal(500m, s.Closing);
        Assert.Equal(520m, s.Credits);
        Assert.Equal(120m, s.Debits);
        Assert.Equal(3, s.Lines.Count);
        Assert.Equal(520m, s.ByKind[EntryKind.Deposit]);
        string text = StatementService.Render(s);
        Assert.Contains("Statement 2026-06", text, StringComparison.Ordinal);
        Assert.Contains("Closing balance 500.00", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task The_month_must_exist(int month)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<StatementService>(scope).BuildAsync(Guid.NewGuid(), 2026, month, BankFixture.Token)).HasError("month.invalid"));
    }

    [Fact]
    public async Task Unknown_accounts_have_no_statement()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Assert.True((await fixture.Get<StatementService>(scope).BuildAsync(Guid.NewGuid(), 2026, 6, BankFixture.Token)).HasError("account.notFound"));
    }
}
""")

emit("tests/Bank.Application.Tests/Core/CustomerServiceTests.cs", """
namespace Bank.Application.Tests.Core;

[Collection("Bank")]
public sealed class CustomerServiceTests(BankFixture fixture)
{
    [Theory]
    [InlineData("NL", Segment.Retail, "4000", RiskRating.Low)]
    [InlineData("NL", Segment.Business, "4000", RiskRating.Medium)]
    [InlineData("PT", Segment.Retail, "4000", RiskRating.Medium)]
    [InlineData("PT", Segment.Business, "0", RiskRating.High)]
    [InlineData("DE", Segment.Retail, "60000", RiskRating.Medium)]
    [InlineData("LU", Segment.Premier, "0", RiskRating.Medium)]
    public void Initial_risk_adds_up_points(string country, Segment segment, string income, RiskRating expected) =>
        Assert.Equal(expected, CustomerService.InitialRisk(new RegisterCustomer("A", new DateOnly(1980, 1, 1), country, segment, decimal.Parse(income, System.Globalization.CultureInfo.InvariantCulture))));

    [Theory]
    [InlineData("", "NL", "name.required")]
    [InlineData("Ann", "nl", "country.format")]
    [InlineData("Ann", "XX", "country.sanctioned")]
    public async Task Invalid_registrations_are_refused(string name, string country, string code)
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer(name, new DateOnly(1990, 1, 1), country, Segment.Retail, 1000m), BankFixture.Token);
        Assert.True(result.HasError(code));
    }

    [Fact]
    public async Task A_birth_date_in_the_future_is_refused()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer("Ann", new DateOnly(2027, 1, 1), "NL", Segment.Retail, 1000m), BankFixture.Token);
        Assert.True(result.HasError("dob.future"));
    }

    [Fact]
    public async Task Registration_trims_the_name_and_stores_the_customer()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        Result<Customer> result = await fixture.Get<CustomerService>(scope).RegisterAsync(new RegisterCustomer("  Ann Smit ", new DateOnly(1990, 1, 1), "NL", Segment.Retail, 1000m), BankFixture.Token);
        Assert.Equal("Ann Smit", result.Value!.Name);
        Assert.NotNull(await fixture.Get<ICustomerRepository>(scope).GetAsync(result.Value.Id, BankFixture.Token));
    }

    [Fact]
    public async Task Risk_review_raises_the_rating_of_deeply_overdrawn_customers()
    {
        Customer customer = await fixture.NewCustomerAsync(income: 100m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        var accounts = fixture.Get<Accounts.AccountService>(scope);
        Account account = (await accounts.OpenAsync(customer.Id, "CUR", "EUR", 1000m, BankFixture.Token)).Value!;
        await accounts.WithdrawAsync(account.Id, 400m, "x", BankFixture.Token);
        Result<Customer> reviewed = await fixture.Get<CustomerService>(scope).ReviewRiskAsync(customer.Id, BankFixture.Token);
        Assert.Equal(RiskRating.Medium, reviewed.Value!.Risk);
    }

    [Fact]
    public async Task Risk_review_lowers_medium_customers_in_good_standing()
    {
        Customer customer = await fixture.NewCustomerAsync(segment: Segment.Business);
        Assert.Equal(RiskRating.Medium, customer.Risk);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        var accounts = fixture.Get<Accounts.AccountService>(scope);
        await accounts.OpenAsync(customer.Id, "CUR", "EUR", 0m, BankFixture.Token);
        await accounts.OpenAsync(customer.Id, "SAV", "EUR", 0m, BankFixture.Token);
        Result<Customer> reviewed = await fixture.Get<CustomerService>(scope).ReviewRiskAsync(customer.Id, BankFixture.Token);
        Assert.Equal(RiskRating.Low, reviewed.Value!.Risk);
        Assert.True((await fixture.Get<CustomerService>(scope).ReviewRiskAsync(Guid.NewGuid(), BankFixture.Token)).HasError("customer.notFound"));
    }
}
""")

opens = "\n".join(
    f"        Assert.True((await fixture.Get<Bank.Application.{m['name']}.{m['name']}Service>(scope).OpenAsync(new ProductRequest(customer.Id, {s(amount_and_term(m)[0])}m, {amount_and_term(m)[1]}, \"EUR\"), BankFixture.Token)).IsSuccess, \"{m['name']}\");"
    for m in MODULES)
emit("tests/Bank.Application.Tests/EndToEnd/MonthEndTests.cs", fill("""
using Bank.Application.MonthEnd;
using Bank.Application.Reporting;

namespace Bank.Application.Tests.EndToEnd;

/// <summary>Whole-bank scenarios: every product opened for a customer, then month-end and reporting over all of them.</summary>
public sealed class MonthEndTests(EndToEndFixture fixture) : IClassFixture<EndToEndFixture>
{
    private async Task<Customer> CustomerWithEveryProductAsync()
    {
        Customer customer = await fixture.NewCustomerAsync(income: 6000m);
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
@@OPENS@@
        return customer;
    }

    [Fact]
    public async Task Month_end_processes_every_product()
    {
        await CustomerWithEveryProductAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        MonthEndReport report = await fixture.Get<MonthEndProcessor>(scope).RunAsync(MonthEndProcessor.LastDayOf(2026, 6), BankFixture.Token);
        Assert.Equal(@@COUNT@@, report.Products.Count);
        Assert.True(report.Contracts >= @@COUNT@@);
        Assert.True(report.TotalCredited > 0m);
        Assert.True(report.TotalCharged > 0m);
        Assert.NotNull(report.Largest);
        Assert.Equal(report.Products.OrderBy(p => p.Product, StringComparer.Ordinal).Select(p => p.Product), report.Products.Select(p => p.Product));
    }

    [Fact]
    public async Task Reporting_shows_exposure_per_product_and_risk()
    {
        Customer customer = await CustomerWithEveryProductAsync();
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        ReportingService reporting = fixture.Get<ReportingService>(scope);
        IReadOnlyList<ExposureLine> exposure = await reporting.ExposureAsync(BankFixture.Token);
        Assert.Equal(@@COUNT@@, exposure.Count);
        Assert.All(exposure, line => Assert.True(line.Amount > 0m && line.Contracts > 0));
        IReadOnlyDictionary<RiskRating, decimal> byRisk = await reporting.ExposureByRiskAsync(BankFixture.Token);
        Assert.True(byRisk[RiskRating.Low] > 0m);
        IReadOnlyList<(Guid Customer, decimal Amount)> top = await reporting.TopCustomersAsync(3, BankFixture.Token);
        Assert.Equal(3, top.Count);
        Assert.True(top[0].Amount >= top[1].Amount);
        Assert.Contains(customer.Id, (await reporting.TopCustomersAsync(1000, BankFixture.Token)).Select(t => t.Customer));
    }

    [Fact]
    public async Task Month_end_is_refused_mid_month()
    {
        await using AsyncServiceScope scope = fixture.Provider.CreateAsyncScope();
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Get<MonthEndProcessor>(scope).RunAsync(new DateOnly(2026, 6, 15), BankFixture.Token));
    }

    [Theory]
    [InlineData(2026, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2026, 12, 31)]
    public void Last_day_of_a_month(int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), MonthEndProcessor.LastDayOf(year, month));
}
""", OPENS=opens, COUNT=len(MODULES)))

# ---------------------------------------------------------------------------------------------------------------------
# Tests: Bank.Domain.Tests.

emit("tests/Bank.Domain.Tests/MoneyTests.cs", """
using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("10.25", "4.75", "15.00")]
    [InlineData("-3", "3", "0")]
    [InlineData("0.1", "0.2", "0.3")]
    public void Adding(string a, string b, string sum) =>
        Assert.Equal(new Money(D(sum), "EUR"), new Money(D(a), "EUR") + new Money(D(b), "EUR"));

    [Fact]
    public void Currencies_do_not_mix()
    {
        Assert.Throws<CurrencyMismatchException>(() => new Money(1m, "EUR") + new Money(1m, "USD"));
        Assert.Throws<CurrencyMismatchException>(() => new Money(1m, "EUR") > new Money(1m, "USD"));
    }

    [Fact]
    public void Comparisons()
    {
        var one = new Money(1m, "EUR");
        var two = new Money(2m, "EUR");
        Assert.True(two > one);
        Assert.True(one < two);
        Assert.True(one <= new Money(1m, "EUR"));
        Assert.True(two >= one);
        Assert.False(one >= two);
        Assert.Equal(new Money(-1m, "EUR"), one - two);
        Assert.True((one - two).IsNegative);
        Assert.Equal(one, (one - two).Abs());
    }

    [Theory]
    [InlineData("2.345", "EUR", "2.34")]
    [InlineData("2.355", "EUR", "2.36")]
    [InlineData("123.5", "JPY", "124")]
    public void Rounding_follows_the_currency(string amount, string currency, string expected) =>
        Assert.Equal(D(expected), new Money(D(amount), currency).Round().Amount);

    [Fact]
    public void Text() => Assert.Equal("1,234.50 EUR", new Money(1234.5m, "EUR").ToString());

    [Fact]
    public void Currency_table()
    {
        Assert.True(Currencies.IsSupported("CHF"));
        Assert.False(Currencies.IsSupported("XYZ"));
        Assert.False(Currencies.IsSupported(null));
        Assert.Equal(0, Currencies.DecimalPlaces("JPY"));
        Assert.Equal(2, Currencies.DecimalPlaces("XYZ"));
        Assert.Equal(6, Currencies.All.Count);
    }

    private static decimal D(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
""")

emit("tests/Bank.Domain.Tests/AccountTests.cs", """
using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class AccountTests
{
    private static Account New(decimal overdraft = 0m) => new(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1), overdraft);

    [Fact]
    public void Credit_and_debit()
    {
        Account account = New(overdraft: 100m);
        account.Credit(50m);
        account.Debit(120m);
        Assert.Equal(-70m, account.Balance);
        Assert.Equal(30m, account.Available);
        InsufficientFundsException ex = Assert.Throws<InsufficientFundsException>(() => account.Debit(30.01m));
        Assert.Equal(30m, ex.Available);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Amounts_must_be_positive(string amount)
    {
        Account account = New();
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Throws<DomainException>(() => account.Credit(value));
        Assert.Throws<DomainException>(() => account.Debit(value));
    }

    [Fact]
    public void Frozen_and_closed_accounts()
    {
        Account account = New();
        account.Freeze();
        Assert.Throws<AccountNotOpenException>(() => account.Credit(1m));
        account.Unfreeze();
        account.Credit(1m);
        Assert.Throws<DomainException>(account.Close);
        account.Debit(1m);
        account.Close();
        Assert.Equal(AccountStatus.Closed, account.Status);
        Assert.Throws<AccountNotOpenException>(account.Freeze);
    }

    [Fact]
    public void Overdraft_changes()
    {
        Account account = New(overdraft: 100m);
        account.Debit(80m);
        Assert.Throws<DomainException>(() => account.ChangeOverdraft(50m));
        Assert.Throws<DomainException>(() => account.ChangeOverdraft(-1m));
        account.ChangeOverdraft(80m);
        Assert.Equal(0m, account.Available);
    }

    [Fact]
    public void Ledger_entries_know_their_sign()
    {
        var credit = new LedgerEntry(Guid.NewGuid(), Guid.NewGuid(), 5m, "EUR", EntryKind.Interest, DateTimeOffset.UnixEpoch, "i");
        var debit = credit with { Kind = EntryKind.Fee };
        Assert.Equal(5m, credit.SignedAmount);
        Assert.Equal(-5m, debit.SignedAmount);
    }
}
""")

emit("tests/Bank.Domain.Tests/CustomerTests.cs", """
using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class CustomerTests
{
    [Theory]
    [InlineData(2000, 6, 15, 26)]
    [InlineData(2000, 6, 16, 25)]
    [InlineData(2008, 6, 15, 18)]
    [InlineData(2008, 6, 16, 17)]
    public void Age_counts_full_years(int year, int month, int day, int age)
    {
        var customer = new Customer(Guid.NewGuid(), "A", new DateOnly(year, month, day), "NL", RiskRating.Low, Segment.Retail, 0m);
        Assert.Equal(age, customer.AgeOn(new DateOnly(2026, 6, 15)));
        Assert.Equal(age >= 18, customer.IsAdultOn(new DateOnly(2026, 6, 15)));
    }

    [Fact]
    public void Business_customers_are_labelled() =>
        Assert.Equal("Acme (business)", new Customer(Guid.NewGuid(), "Acme", new DateOnly(2000, 1, 1), "NL", RiskRating.Low, Segment.Business, 0m).DisplayName);

    [Theory]
    [InlineData("NL", "ABNA", 417164300L)]
    [InlineData("DE", "DEUT", 123456789L)]
    public void Iban_round_trip(string country, string bank, long number)
    {
        string iban = Iban.For(country, bank, number);
        Assert.StartsWith(country, iban, StringComparison.Ordinal);
        Assert.True(Iban.IsValid(iban));
        Assert.False(Iban.IsValid(iban[..^1] + (iban[^1] == '0' ? '1' : '0')));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NL12")]
    [InlineData("NL91 ABNA 0417 1643 0!")]
    public void Invalid_ibans(string? iban) => Assert.False(Iban.IsValid(iban));

    [Fact]
    public void Results_carry_errors()
    {
        Result<int> ok = Result<int>.Ok(2);
        Assert.Equal(4, ok.Map(v => v * 2).Value);
        Result<int> failed = Result<int>.Fail(Error.NotFound("thing"));
        Assert.True(failed.Map(v => v * 2).HasError("thing.notFound"));
        Assert.False(failed.IsSuccess);
    }
}
""")

policy_tests = []
for m in MODULES:
    name = m["name"]
    young = max(0, m["minage"] - 1)
    born_young = 2026 - young
    policy_tests.append(fill("""
    [Fact]
    public void @@M@@_eligibility()
    {
        Assert.True(Products.@@M@@Policy.IsEligible(Person(1980, "NL"), Today));
        Assert.False(Products.@@M@@Policy.IsEligible(Person(1980, "PT"), Today));
        Assert.False(Products.@@M@@Policy.IsEligible(Person(1980, "NL", RiskRating.Prohibited), Today));
@@YOUNG@@    }

    [Theory]
    [InlineData(Segment.Premier, "@@GOLD@@", ProductTier.Gold)]
    [InlineData(Segment.Business, "@@GOLD@@", ProductTier.Silver)]
    [InlineData(Segment.Retail, "@@SILVER@@", ProductTier.Silver)]
    [InlineData(Segment.Retail, "@@BELOW@@", ProductTier.Bronze)]
    public void @@M@@_tiers(Segment segment, string amount, ProductTier expected) =>
        Assert.Equal(expected, Products.@@M@@Policy.TierFor(Person(1980, "NL", segment: segment), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
""", M=name, GOLD=s(m["gold"]), SILVER=s(m["silver"]), BELOW=s(m["silver"] - 1),
        YOUNG=f"        Assert.False(Products.{name}Policy.IsEligible(Person({born_young}, \"NL\"), Today));\n" if m["minage"] > 0 else ""))
emit("tests/Bank.Domain.Tests/PolicyTests.cs", fill("""
using Bank.Domain;

namespace Bank.Domain.Tests;

public sealed class PolicyTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    private static Customer Person(int birthYear, string country, RiskRating risk = RiskRating.Low, Segment segment = Segment.Retail) =>
        new(Guid.NewGuid(), "P", new DateOnly(birthYear, 1, 1), country, risk, segment, 3000m);
@@TESTS@@}
""", TESTS="".join(policy_tests)))

# ---------------------------------------------------------------------------------------------------------------------

if __name__ == "__main__":
    for path, text in sorted(FILES.items()):
        full = os.path.join(TARGET, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", newline="\n") as f:
            f.write(text)
    print(f"wrote {len(FILES)} files to {TARGET}")
