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

## CountingContext

The tests below call the code on a `CountingContext`, a `SynchronizationContext` that counts the work sent back to it. It comes from the
package `MutateNet.Testing`, which has no dependencies and works with any test framework:

```sh
dotnet add package MutateNet.Testing --prerelease
```

If you would rather not add a package, copy the class into your tests:
[CountingContext.cs](../src/Mutate.Testing/CountingContext.cs) is one file. The Bank sample has a shorter version in its test.

| Member | What it does |
| --- | --- |
| `Call(method)` | Runs a method on the context, puts the previous context back and returns what the method returns |
| `Posts` | How many times work was sent to the context |
| `IsCurrent` | Whether the running code is on the context |

It runs the work on the thread pool, so a test cannot deadlock on it. Check `Posts` rather than blocking a single-threaded context: a `ConfigureAwait` mutant that
only deadlocks its tests counts as survived, because none of them checked where the code goes on.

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
```

## `ConfigureAwait(true)`

Code that touches a user interface has to come back to its context. Neither the samples nor mutate.net itself has such a call, so there is no
real example here. The test works the other way round: call the method with `ui.Call(...)`, let what it calls after the await store
`ui.IsCurrent`, end the awaited task, and check that the stored value is `true`.

## The evidence

Measured on 2026-12-24 on the C# Bank, .NET 10, xUnit v3. First with edits made by hand, without mutate.net:

| Code | Test | Result |
| --- | --- | --- |
| Original | Both cases of the `StatementService` test | pass, 20 of 20 runs |
| Every `ConfigureAwait(false)` in `Bank.Application` changed to `true` (197), or removed | The same | both cases fail (`Expected: 0, Actual: 1`), 20 of 20 runs with `true`, and in the one run with them removed |
| A class written for the check, with `ConfigureAwait(true)` changed to `false` | A test as described above | fails, 20 of 20 runs; passes 20 of 20 on the original |

With mutate.net, after the `async.configure-await-capture` mutant became stricter (below):

| Tests | Result |
| --- | --- |
| All unit and integration tests of `Bank.Application`, two runs | Of the 197 `ConfigureAwait` mutants, 2 are killed and 195 survive, the same ones in both runs. The 2 are the calls in `StatementService`, which only the test above checks. |
| The class written for the check and a service like the one above, with tests that only await them | both mutants survive |
| The same with the two `CountingContext` tests, from the packed `MutateNet.Testing` | both mutants are killed |

This matches the change by hand: with all 197 calls changed to `true`, the 199 integration tests still pass, and so do the unit tests other than the
`StatementService` one.

## What a kill tells you

A killed `ConfigureAwait` mutant means that a test notices where the code after the await runs. Reaching the await is not enough: without a
context both mutants await as the original does and survive.

Up to preview7, `async.configure-await-capture` failed at the await, so any test that awaited the call killed it. Expect more survivors, and a lower
score, after an update: `Bank.Application` goes from 86.4% to 80.8%. Verdicts that an older version stored for this mutator are not
reused.

With a context, mutate.net's mutants send the task's outcome through it every time, also when the task is already done. That keeps the verdict the same
on every run. A test by hand still needs a task that waits, as above.

Is it worth a test for every call? For a library that desktop or classic ASP.NET apps call, a missing `ConfigureAwait(false)` can deadlock them, so
yes for its public methods. ASP.NET Core and console apps have no `SynchronizationContext`; there, leaving the mutants out is reasonable.

To leave the mutants out, use `--exclude-mutator async.configure-await-capture --exclude-mutator async.configure-await-release`, or `"excludeMutators"` in `mutate.json`.
