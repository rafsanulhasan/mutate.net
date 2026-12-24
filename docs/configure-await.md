# Killing ConfigureAwait mutants

A test can kill a `ConfigureAwait` change, on every run. This page shows how, with tests that were checked by changing the code
by hand as well as with mutate.net. The mutants are on by default and count in the score.

| Mutant | Changes | Killed by a test that |
| --- | --- | --- |
| `async.configure-await-capture` | `ConfigureAwait(false)`: the code after the await needs the caller's context | calls the method on a `SynchronizationContext` and checks that nothing is sent to it |
| `async.configure-await-release` | `ConfigureAwait(true)`: the code after the await leaves the caller's context | calls the method on a `SynchronizationContext` and checks that the code after the await runs there |

## What the test needs

1. **A context.** Without a `SynchronizationContext`, `true` and `false` do the same. The test sets one of its own for the call.
2. **A task that is still running at the await.** After a task that is already done, the code goes on at once and the flag does nothing. A
   `TaskCompletionSource` that the test completes after the call settles this without delays, so there is no race.
3. **One waiting await at a time.** After the first await with `ConfigureAwait(false)` that has to wait, the code is no longer on the
   context, so later awaits in the method have nothing to return to. Give each await a case in which the earlier ones are done.

## `ConfigureAwait(false)`

`StatementService.BuildAsync` in the [Bank sample](../samples/Bank/csharp/src/Bank.Application/Statements/StatementService.cs) has two awaits:

```csharp
Account? account = await accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
...
IReadOnlyList<LedgerEntry> entries = await ledger.ForAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
```

This xUnit v3 test kills the change of either one. `WaitingStores` returns the tasks of two `TaskCompletionSource`s; the whole file is
[StatementServiceContextTests.cs](../samples/Bank/csharp/tests/Bank.Application.UnitTests/Statements/StatementServiceContextTests.cs).

```csharp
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
```

## `ConfigureAwait(true)`

Code that touches a user interface has to come back to its context:

```csharp
public sealed class BalanceView(Action<decimal> show)
{
    public async Task LoadAsync(Task<decimal> balance)
    {
        decimal amount = await balance.ConfigureAwait(true);
        show(amount); // must run on the UI's context
    }
}
```

The test looks at the context the code after the await runs on:

```csharp
[Fact]
public async Task The_balance_is_shown_on_the_ui_context()
{
    var ui = new UiContext();
    var balance = new TaskCompletionSource<decimal>();
    SynchronizationContext? shownOn = null;
    var view = new BalanceView(_ => shownOn = SynchronizationContext.Current);

    SynchronizationContext? before = SynchronizationContext.Current;
    SynchronizationContext.SetSynchronizationContext(ui);
    Task loading = view.LoadAsync(balance.Task);
    SynchronizationContext.SetSynchronizationContext(before);
    balance.SetResult(12.5m);
    await loading;

    Assert.Same(ui, shownOn);
}

/// <summary>Runs what is sent to it with itself as the current context, as a UI does.</summary>
private sealed class UiContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => ThreadPool.QueueUserWorkItem(_ =>
    {
        SetSynchronizationContext(this);
        try
        {
            d(state);
        }
        finally
        {
            SetSynchronizationContext(null);
        }
    });
}
```

## The evidence

Measured on 2026-12-24 on the C# Bank, .NET 10, xUnit v3. The first three rows are edits made by hand, without mutate.net:

| Code | Test | Result |
| --- | --- | --- |
| Original | Both cases of the `StatementService` test | pass, 20 of 20 runs |
| Every `ConfigureAwait(false)` in `Bank.Application` changed to `true` (197), or removed | The same | both cases fail (`Expected: 0, Actual: 1`), 20 of 20 runs with `true`, and in the one run with them removed |
| `BalanceView` with `true` changed to `false` | The `BalanceView` test | fails, 20 of 20 runs; passes 20 of 20 on the original |
| mutate.net, unit tests without these tests | | the 3 mutants have no coverage |
| mutate.net, unit tests with them | | all 3 are killed, by these tests |

## What a kill tells you

**A killed `async.configure-await-capture` mutant does not prove that you have such a test.** mutate.net's mutant fails at the await
once the task is done, as it would for a caller that blocks its only thread. So every test that awaits the call kills it, even one that never
looks at the context. With all 197 calls in `Bank.Application` changed to `true` by hand, its 199 integration tests still pass; mutate.net
reports all 197 mutants as killed with them. They add 0.8 points to that project's score (86.4%, 85.6% without them).

To be sure that a test guards the call, change it by hand and see the test fail.

`async.configure-await-release` is stricter: without a context it does nothing, so only a test with a context can kill it.

To leave the mutants out, use `--exclude-mutator "async.*"` (the group has only these two), or `"excludeMutators"` in `mutate.json`.
