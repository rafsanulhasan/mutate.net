# Mutants of parallel tasks

C# and F# code that runs several tasks at once gets mutants that change how many of them run, how many are waited for, and what happens when
one fails. This page says what each mutant does and which test kills it.

| Mutant | Changes | Killed by a test that | Profile |
| --- | --- | --- | --- |
| `async.whenall-to-whenany` | `Task.WhenAll(tasks)`: goes on once one task is done | checks the results or the effects of all tasks, or that a failure of one gets through | default |
| `async.whenany-to-whenall` | `Task.WhenAny(tasks)`: waits for all tasks, and gives the one that ended last | has one task that does not end, or fails, or gives another result | default |
| `parallel.first-item-only` | `Parallel.ForEach` and `Parallel.ForEachAsync`: handle only the first item | runs the loop over two items or more and checks all of them | default |
| `parallel.ignore-failures` | `Parallel.ForEachAsync`: its exceptions are lost, as when nobody awaits it | has an item that fails and expects the exception | default |
| `parallel.one-at-a-time` | `Parallel.ForEach` and `Parallel.ForEachAsync`: `MaxDegreeOfParallelism = 1` | has two items that wait for each other | strong |

`parallel.one-at-a-time` is in the strong profile, since most code gives the same result one item at a time, only later. Turn it on with
`--mutator-profile strong` or `--include-mutator parallel.one-at-a-time`. `--exclude-mutator "parallel.*"` turns the loops' mutants off.

## Why it is not a plain swap

`Task.WhenAll` and `Task.WhenAny` return different types, so swapping the names compiles only where the result is not used. And what the
swapped call does depends on which tasks happen to be done, so the same mutant could be killed in one run and survive the next. The
mutants call small helpers instead, which keep the type of the original:

- **`WhenAll` → `WhenAny`** gives an array as long as the original's, with only the result of the task that ended first; the others have the
  default value (`0`, `null`), even when their tasks are done too. A failed task does not throw. With fewer than two tasks it does what the original does.
- **`WhenAny` → `WhenAll`** throws when one of the tasks fails, as `WhenAll` does.
- **`parallel.ignore-failures`** still waits for the loop, and a canceled loop still ends as canceled.

After `WhenAll` → `WhenAny` the other tasks can still be running when the test ends. Such a mutant gets a test process of its own, so they cannot disturb
the mutants after it.

One thing is left to timing: tasks without a result that are running at the call and end moments after the first. Whether the test sees their
effects is then a race, as it is in the changed code itself. A test that holds one task back, as below, settles it.

## Tests that kill them

```csharp
public async Task<decimal> TotalAsync(string[] shops)
{
    decimal[] prices = await Task.WhenAll(shops.Select(source.PriceAsync));
    return prices.Sum();
}

public async Task<decimal> FastestAsync(string[] shops)
{
    Task<decimal> first = await Task.WhenAny(shops.Select(source.PriceAsync));
    return await first;
}
```

The total of several shops kills `WhenAll` → `WhenAny`. For `WhenAny` → `WhenAll`, one shop never answers:

```csharp
[Fact]
public async Task The_fastest_shop_does_not_wait_for_the_others()
{
    var shops = new Shops { Never = "a" }; // returns the task of a TaskCompletionSource that nobody completes

    decimal price = await new Prices(shops).FastestAsync(["a", "bb"]).WaitAsync(TimeSpan.FromSeconds(1), Token);

    Assert.Equal(2m, price);
}
```

`WaitAsync` matters: without it the mutant waits forever, and a run that ends in a timeout does not count as a kill. The same goes for code
such as `Task.WhenAny(work, Task.Delay(timeout))`, where the mutant waits for the whole delay: use a short timeout in the test.

For a loop, check every item, let one fail, and let two wait for each other:

```csharp
[Fact]
public async Task A_shop_that_fails_fails_the_save() =>
    await Assert.ThrowsAsync<InvalidOperationException>(() => new Prices(new Shops { Fails = "bb" }).SaveAllAsync(["a", "bb"], Token));

[Fact]
public async Task Two_shops_are_saved_at_once()
{
    var shops = new Shops { WaitFor = 2 }; // each save ends only when two have started

    await new Prices(shops).SaveAllAsync(["a", "bb"], Token).WaitAsync(TimeSpan.FromSeconds(1), Token);
}
```

## Mutants that survive for a good reason

- `await Task.WhenAll(a, b)` followed by `await a` and `await b` (or `a.Result`): the later lines wait for the tasks anyway, so `WhenAny` changes
  nothing but which exception comes first. Use the array `WhenAll` returns, or leave the mutant out with
  `// mutate-disable-next-line async.whenall-to-whenany` (C#).
- A list that never has more than one task or item in the tests: add a case with two.

## What is left alone

- `Parallel.For`, `Parallel.ForAsync`, `Parallel.Invoke`, `Task.WaitAll` and `Task.WaitAny`.
- Calls with named arguments, and `Task.WhenAll(span)` with a span the code already has.
- The first item of a `Partitioner`; its loops do get `parallel.one-at-a-time`.
- In F#, `Async.Parallel` and `Array.Parallel`.
