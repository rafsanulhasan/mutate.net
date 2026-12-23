namespace Bank.Application.Tests.Journeys;

/// <summary>One product through its public services, so that a journey can be told once and run for all twelve.</summary>
public abstract class Product(IServiceProvider services)
{
    protected T Get<T>()
        where T : notnull => services.GetRequiredService<T>();

    public abstract Task<Result<ProductContract>> OpenAsync(ProductRequest request);

    public abstract Task<decimal> PortfolioAsync();

    public abstract Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync();

    public abstract Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd);

    /// <summary>The contracts as customers see them.</summary>
    public abstract IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today);

    public static Product For(string code, IServiceProvider services) => code switch
    {
        "SAV7" => new SavingsProduct(services),
        "CHE8" => new CheckingProduct(services),
        "TER11" => new TermDepositProduct(services),
        "REW7" => new RewardsProduct(services),
        "MOR8" => new MortgageProduct(services),
        "PER12" => new PersonalLoanProduct(services),
        "CAR7" => new CarLoanProduct(services),
        "CRE10" => new CreditCardProduct(services),
        "PAY8" => new PaymentsProduct(services),
        "FRA5" => new FraudProduct(services),
        "FOR15" => new ForeignExchangeProduct(services),
        "COM10" => new ComplianceProduct(services),
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "No such product."),
    };

    private sealed class SavingsProduct(IServiceProvider services) : Product(services)
    {
        private Application.Savings.SavingsService Service => Get<Application.Savings.SavingsService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Savings.SavingsMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class CheckingProduct(IServiceProvider services) : Product(services)
    {
        private Application.Checking.CheckingService Service => Get<Application.Checking.CheckingService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Checking.CheckingMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class TermDepositProduct(IServiceProvider services) : Product(services)
    {
        private Application.TermDeposit.TermDepositService Service => Get<Application.TermDeposit.TermDepositService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.TermDeposit.TermDepositMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class RewardsProduct(IServiceProvider services) : Product(services)
    {
        private Application.Rewards.RewardsService Service => Get<Application.Rewards.RewardsService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Rewards.RewardsMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class MortgageProduct(IServiceProvider services) : Product(services)
    {
        private Application.Mortgage.MortgageService Service => Get<Application.Mortgage.MortgageService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Mortgage.MortgageMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class PersonalLoanProduct(IServiceProvider services) : Product(services)
    {
        private Application.PersonalLoan.PersonalLoanService Service => Get<Application.PersonalLoan.PersonalLoanService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.PersonalLoan.PersonalLoanMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class CarLoanProduct(IServiceProvider services) : Product(services)
    {
        private Application.CarLoan.CarLoanService Service => Get<Application.CarLoan.CarLoanService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.CarLoan.CarLoanMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class CreditCardProduct(IServiceProvider services) : Product(services)
    {
        private Application.CreditCard.CreditCardService Service => Get<Application.CreditCard.CreditCardService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.CreditCard.CreditCardMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class PaymentsProduct(IServiceProvider services) : Product(services)
    {
        private Application.Payments.PaymentsService Service => Get<Application.Payments.PaymentsService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Payments.PaymentsMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class FraudProduct(IServiceProvider services) : Product(services)
    {
        private Application.Fraud.FraudService Service => Get<Application.Fraud.FraudService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Fraud.FraudMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class ForeignExchangeProduct(IServiceProvider services) : Product(services)
    {
        private Application.ForeignExchange.ForeignExchangeService Service => Get<Application.ForeignExchange.ForeignExchangeService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.ForeignExchange.ForeignExchangeMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }

    private sealed class ComplianceProduct(IServiceProvider services) : Product(services)
    {
        private Application.Compliance.ComplianceService Service => Get<Application.Compliance.ComplianceService>();

        public override Task<Result<ProductContract>> OpenAsync(ProductRequest request) => Service.OpenAsync(request, BankFixture.Token);

        public override Task<decimal> PortfolioAsync() => Service.PortfolioAsync(BankFixture.Token);

        public override Task<IReadOnlyDictionary<ProductTier, int>> TierMixAsync() => Service.TierMixAsync(BankFixture.Token);

        public override Task<MonthEndResult> MonthEndAsync(DateOnly monthEnd) => Service.ApplyMonthEndAsync(monthEnd, BankFixture.Token);

        public override IReadOnlyList<string> Show(IEnumerable<ProductContract> contracts, DateOnly today) =>
            [.. Application.Compliance.ComplianceMapper.ToViews(contracts, today).Select(v => $"{v.Reference} | {v.Amount} | {v.Rate} | {v.Tier} | {v.Term} | {v.Status}")];
    }
}
