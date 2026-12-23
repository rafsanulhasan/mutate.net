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

/// <summary>A bank with nothing in it.</summary>
public sealed class EmptyBankFixture : BankFixture
{
    protected override Task SeedAsync() => Task.CompletedTask;
}

/// <summary>For end-to-end tests that open every product: a short delay, as against a local database.</summary>
public sealed class EndToEndFixture() : BankFixture(TimeSpan.FromMilliseconds(2));

[CollectionDefinition("Bank")]
public sealed class BankCollection : ICollectionFixture<BankFixture>;
