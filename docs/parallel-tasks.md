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

The examples are from mutate.net's own code and tests. When several test projects run together, their coverage passes start side by side
(shortened from [CompositeTestRunner.cs](../src/Mutate.Core/CompositeTestRunner.cs)):

```csharp
CoverageResult[] results = await Task.WhenAll(runners.Select(r => r.RunCoveragePassAsync(cancellationToken)));
```

A test that asks for the results of all of them kills `WhenAll` → `WhenAny`, which gives only one
([CompositeTestRunnerTests.cs](../tests/Mutate.Core.Tests/CompositeTestRunnerTests.cs)):

```csharp
await using ITestRunner composite = new CompositeTestRunner([first, second]);

CoverageResult coverage = await composite.RunCoveragePassAsync(TestContext.Current.CancellationToken);

Assert.Equal(["0|t", "1|t"], coverage.Tests.Select(t => t.TestId));
```

For `WhenAny` → `WhenAll`, one of the tasks must not end. [TestHost.cs](../src/Mutate.Mtp/TestHost.cs) waits for the test run or its time
limit, whichever comes first:

```csharp
finished = await Task.WhenAny(run, failed, limit);
```

In this test the run never ends ([TestHostTests.cs](../tests/Mutate.Mtp.Tests/TestHostTests.cs), shortened):

```csharp
[Fact]
public async Task A_run_that_stops_finishing_tests_is_a_timeout_after_the_extra_time()
{
    await using FakeHost host = NewHost(new FakeTest("a"), new FakeTest("b"));
    host.AfterEachTest = h => h.State.Add("first") ? Task.Delay(600, Token) : new TaskCompletionSource().Task; // nobody completes it

    await Assert.ThrowsAsync<HostTimeoutException>(() =>
        host.RunAsync(["a", "b"], stopAtFirstFailure: true, TimeSpan.FromMilliseconds(1000), Token).WaitAsync(TimeSpan.FromSeconds(30), Token));

    Assert.True(host.Killed);
}
```

`WaitAsync` matters: without it the mutant waits forever. Such a timeout counts as killed once a [second look](loop-detection.md#the-second-look-killed-survived-or-unconfirmed) confirms it, but it takes the time limit three times over. Keep the time limits in such a
test short, because the mutant of `Task.WhenAny(work, Task.Delay(timeout))` waits for the whole delay.

For a loop, check every item, let one fail, and let some wait for each other. mutate.net tests its mutants in a `Parallel.ForEachAsync`
([MutantScheduler.cs](../src/Mutate.Core/MutantScheduler.cs)), and these two tests are in
[MutantSchedulerDetailTests.cs](../tests/Mutate.Core.Tests/MutantSchedulerDetailTests.cs) (the first is the second half of its test):

```csharp
[Fact]
public async Task No_more_mutants_run_at_once_than_asked_and_as_many_as_asked()
{
    int arrived = 0;
    var met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var together = new Runner(new CoverageResult([T("a", 1, 1, 2, 3)], []))
    {
        Run = async _ =>
        {
            if (Interlocked.Increment(ref arrived) == 3)
            {
                met.SetResult();
            }

            await met.Task.WaitAsync(TimeSpan.FromSeconds(20)); // each of the three waits for the other two
            return s_survived;
        },
    };
    await Run([M(1), M(2), M(3)], together, new SchedulerOptions { Concurrency = 3 });
    Assert.Equal(3, arrived);
}

[Fact]
public async Task A_runner_that_breaks_ends_the_run()
{
    var runner = new Runner(new CoverageResult([T("a", 1, 1, 2)], [])) { Run = _ => throw new InvalidDataException("broken") };

    (await Should.ThrowAsync<InvalidDataException>(() => Run([M(1), M(2)], runner, new SchedulerOptions { Concurrency = 1 }))).Message.ShouldBe("broken");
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
