namespace Bank.Contracts;

public sealed record NewCustomer(string Name, DateOnly DateOfBirth, string Country, string Segment, decimal MonthlyIncome);

public sealed record CustomerDetails(Guid Id, string Name, string Country, string Risk, string Segment, decimal MonthlyIncome);

public sealed record NewAccount(Guid CustomerId, string Currency, decimal Deposit);

public sealed record AccountDetails(Guid Id, string Product, string Currency, decimal Balance, decimal Available, string Status);

public sealed record NewTransfer(Guid From, Guid To, decimal Amount, string Reference, bool Instant);

public sealed record TransferDetails(Guid Id, decimal Debited, decimal Credited, decimal Fee, decimal Rate);

public sealed record LoanApplication(Guid CustomerId, decimal Amount, int TermMonths, string Currency);

public sealed record LoanOffer(decimal Amount, int TermMonths, decimal Rate, decimal MonthlyPayment, string Tier, bool ManualReview);

public sealed record Problem(string Code, string Message);
