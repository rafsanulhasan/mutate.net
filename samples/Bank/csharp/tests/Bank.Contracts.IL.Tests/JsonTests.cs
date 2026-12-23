using System.Text.Json.Serialization.Metadata;
using Bank.Contracts;

namespace Bank.Contracts.IL.Tests;

/// <summary>
/// The generated serializers write and read every message. Their code has no hand-written source, so mutate.net
/// mutates it in the compiled assembly (<c>--il generated</c>).
/// </summary>
public sealed class JsonTests
{
    private static readonly Guid Id = new("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void New_customer() => RoundTrips(
        new NewCustomer("Alex", new DateOnly(1985, 3, 1), "NL", "Retail", 4000.50m),
        BankJsonContext.Default.NewCustomer,
        """{"name":"Alex","dateOfBirth":"1985-03-01","country":"NL","segment":"Retail","monthlyIncome":4000.50}""");

    [Fact]
    public void Customer_details() => RoundTrips(
        new CustomerDetails(Id, "Alex", "NL", "Low", "Retail", 4000m),
        BankJsonContext.Default.CustomerDetails,
        """{"id":"11111111-2222-3333-4444-555555555555","name":"Alex","country":"NL","risk":"Low","segment":"Retail","monthlyIncome":4000}""");

    [Fact]
    public void New_account() => RoundTrips(
        new NewAccount(Id, "EUR", 10m),
        BankJsonContext.Default.NewAccount,
        """{"customerId":"11111111-2222-3333-4444-555555555555","currency":"EUR","deposit":10}""");

    [Fact]
    public void Account_details() => RoundTrips(
        new AccountDetails(Id, "CUR", "EUR", 1m, 2m, "Open"),
        BankJsonContext.Default.AccountDetails,
        """{"id":"11111111-2222-3333-4444-555555555555","product":"CUR","currency":"EUR","balance":1,"available":2,"status":"Open"}""");

    [Fact]
    public void New_transfer() => RoundTrips(
        new NewTransfer(Id, Guid.Empty, 5m, "rent", true),
        BankJsonContext.Default.NewTransfer,
        """{"from":"11111111-2222-3333-4444-555555555555","to":"00000000-0000-0000-0000-000000000000","amount":5,"reference":"rent","instant":true}""");

    [Fact]
    public void Transfer_details() => RoundTrips(
        new TransferDetails(Id, 5.5m, 5m, 0.5m, 1m),
        BankJsonContext.Default.TransferDetails,
        """{"id":"11111111-2222-3333-4444-555555555555","debited":5.5,"credited":5,"fee":0.5,"rate":1}""");

    [Fact]
    public void Loan_application() => RoundTrips(
        new LoanApplication(Id, 1000m, 12, "EUR"),
        BankJsonContext.Default.LoanApplication,
        """{"customerId":"11111111-2222-3333-4444-555555555555","amount":1000,"termMonths":12,"currency":"EUR"}""");

    [Fact]
    public void Loan_offer() => RoundTrips(
        new LoanOffer(1000m, 12, 0.05m, 85.61m, "Silver", true),
        BankJsonContext.Default.LoanOffer,
        """{"amount":1000,"termMonths":12,"rate":0.05,"monthlyPayment":85.61,"tier":"Silver","manualReview":true}""");

    [Fact]
    public void Lists()
    {
        Assert.Equal("""[{"code":"a","message":"b"}]""", JsonSerializer.Serialize([new Problem("a", "b")], BankJsonContext.Default.IReadOnlyListProblem));
        Assert.Equal([new Problem("a", "b")], JsonSerializer.Deserialize("""[{"code":"a","message":"b"}]""", BankJsonContext.Default.IReadOnlyListProblem));
        Assert.Equal("[]", JsonSerializer.Serialize([], BankJsonContext.Default.IReadOnlyListCustomerDetails));
        Assert.Equal("[]", JsonSerializer.Serialize([], BankJsonContext.Default.IReadOnlyListAccountDetails));
    }

    private static void RoundTrips<T>(T message, JsonTypeInfo<T> type, string json)
    {
        Assert.Equal(json, JsonSerializer.Serialize(message, type));
        Assert.Equal(message, JsonSerializer.Deserialize(json, type));
    }
}
