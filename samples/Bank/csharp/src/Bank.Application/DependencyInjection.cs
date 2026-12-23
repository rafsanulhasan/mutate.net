using Microsoft.Extensions.DependencyInjection;

namespace Bank.Application;

public static class DependencyInjection
{
    /// <summary>The product codes, one contract store each.</summary>
    public static IReadOnlyList<string> ProductCodes { get; } = ["SAV7", "CHE8", "TER11", "REW7", "MOR8", "PER12", "CAR7", "CRE10", "PAY8", "FRA5", "FOR15", "COM10"];

    public static IServiceCollection AddBankApplication(this IServiceCollection services)
    {
        services.AddScoped<Accounts.AccountService>();
        services.AddScoped<Transfers.TransferService>();
        services.AddScoped<Statements.StatementService>();
        services.AddSingleton<Customers.RegisterCustomerValidator>();
        services.AddScoped<Customers.CustomerService>();
        services.AddScoped<MonthEnd.MonthEndProcessor>();
        services.AddScoped<Reporting.ReportingService>();
        services.AddSingleton<Savings.SavingsCalculator>();
        services.AddSingleton<Savings.SavingsValidator>();
        services.AddScoped<Savings.SavingsService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Savings.SavingsService>());
        services.AddSingleton<Checking.CheckingCalculator>();
        services.AddSingleton<Checking.CheckingValidator>();
        services.AddScoped<Checking.CheckingService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Checking.CheckingService>());
        services.AddSingleton<TermDeposit.TermDepositCalculator>();
        services.AddSingleton<TermDeposit.TermDepositValidator>();
        services.AddScoped<TermDeposit.TermDepositService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<TermDeposit.TermDepositService>());
        services.AddSingleton<Rewards.RewardsCalculator>();
        services.AddSingleton<Rewards.RewardsValidator>();
        services.AddScoped<Rewards.RewardsService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Rewards.RewardsService>());
        services.AddSingleton<Mortgage.MortgageCalculator>();
        services.AddSingleton<Mortgage.MortgageValidator>();
        services.AddScoped<Mortgage.MortgageService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Mortgage.MortgageService>());
        services.AddSingleton<PersonalLoan.PersonalLoanCalculator>();
        services.AddSingleton<PersonalLoan.PersonalLoanValidator>();
        services.AddScoped<PersonalLoan.PersonalLoanService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<PersonalLoan.PersonalLoanService>());
        services.AddSingleton<CarLoan.CarLoanCalculator>();
        services.AddSingleton<CarLoan.CarLoanValidator>();
        services.AddScoped<CarLoan.CarLoanService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<CarLoan.CarLoanService>());
        services.AddSingleton<CreditCard.CreditCardCalculator>();
        services.AddSingleton<CreditCard.CreditCardValidator>();
        services.AddScoped<CreditCard.CreditCardService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<CreditCard.CreditCardService>());
        services.AddSingleton<Payments.PaymentsCalculator>();
        services.AddSingleton<Payments.PaymentsValidator>();
        services.AddScoped<Payments.PaymentsService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Payments.PaymentsService>());
        services.AddSingleton<Fraud.FraudCalculator>();
        services.AddSingleton<Fraud.FraudValidator>();
        services.AddScoped<Fraud.FraudService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Fraud.FraudService>());
        services.AddSingleton<ForeignExchange.ForeignExchangeCalculator>();
        services.AddSingleton<ForeignExchange.ForeignExchangeValidator>();
        services.AddScoped<ForeignExchange.ForeignExchangeService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<ForeignExchange.ForeignExchangeService>());
        services.AddSingleton<Compliance.ComplianceCalculator>();
        services.AddSingleton<Compliance.ComplianceValidator>();
        services.AddScoped<Compliance.ComplianceService>();
        services.AddScoped<IMonthEndParticipant>(sp => sp.GetRequiredService<Compliance.ComplianceService>());
        return services;
    }
}
