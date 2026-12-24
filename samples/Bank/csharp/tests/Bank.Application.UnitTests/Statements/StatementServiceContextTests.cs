using Bank.Application.Statements;

namespace Bank.Application.Tests.Statements;

/// <summary>
/// Kills the ConfigureAwait mutants of <see cref="StatementService.BuildAsync"/>, and fails just the same when
/// <c>ConfigureAwait(false)</c> is changed to <c>true</c> by hand. A caller that blocks its only thread, as a desktop app can,
/// would deadlock on such a change.
/// </summary>
public sealed class StatementServiceContextTests
{
    // Only an await that has to wait goes through the context, and only the first one that does: the code after it is no
    // longer on the context. So each case lets another await wait and has the other one's answer ready.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Building_a_statement_does_not_need_the_callers_context(bool waitsForTheAccount)
    {
        var account = new Account(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1));
        var stores = new WaitingStores();
        var context = new CountingContext();
        if (!waitsForTheAccount)
        {
            stores.Account.SetResult(account);
        }

        Task<Result<Statement>> building = context.Call(() => new StatementService(stores, stores).BuildAsync(account.Id, 2026, 6, TestContext.Current.CancellationToken));
        Assert.False(building.IsCompleted);
        stores.Account.TrySetResult(account);
        stores.Entries.SetResult([]);

        Assert.True((await building).IsSuccess);
        Assert.Equal(0, context.Posts);
    }

    /// <summary>A caller's context, such as a desktop app's, that counts the work sent back to it.</summary>
    private sealed class CountingContext : SynchronizationContext
    {
        private int _posts;

        public int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            base.Post(d, state);
        }

        /// <summary>Calls <paramref name="method"/> on this context.</summary>
        public T Call<T>(Func<T> method)
        {
            SynchronizationContext? before = Current;
            SetSynchronizationContext(this);
            try
            {
                return method();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }

    /// <summary>Stores that answer when the test says so.</summary>
    private sealed class WaitingStores : IAccountRepository, ILedger
    {
        public TaskCompletionSource<Account?> Account { get; } = new();

        public TaskCompletionSource<IReadOnlyList<LedgerEntry>> Entries { get; } = new();

        public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Account.Task;

        public Task<IReadOnlyList<LedgerEntry>> ForAccountAsync(Guid accountId, CancellationToken cancellationToken = default) => Entries.Task;

        public Task AddAsync(Account account, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<Account>> ByCustomerAsync(Guid customerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<Account>> AllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
