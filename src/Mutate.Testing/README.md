# MutateNet.Testing

Helpers for tests that kill mutants, from [mutate.net](https://github.com/rafsanulhasan/mutate.net). No dependencies; works with xUnit, NUnit,
MSTest and TUnit, on .NET and .NET Framework 4.6.1 or later.

```sh
dotnet add package MutateNet.Testing --prerelease
```

## CountingContext

A `SynchronizationContext` that counts the work sent back to it, to test `ConfigureAwait`:

```csharp
[Fact]
public async Task Loading_does_not_need_the_callers_context()
{
    var context = new CountingContext();
    var stored = new TaskCompletionSource<Order>();           // still running when it is awaited
    var service = new OrderService(new FakeStore(stored.Task));

    Task<Order> loading = context.Call(() => service.LoadAsync(1));
    stored.SetResult(new Order(1));
    await loading;

    Assert.Equal(0, context.Posts);                           // 1 without ConfigureAwait(false)
}
```

For code that must come back to its context, use `IsCurrent` in what the code after the await calls, or check that `Posts` is not 0.

- `Call(method)` runs a method on the context and returns what it returns.
- `Posts` is how many times work was sent to the context.
- `IsCurrent` tells whether the running code is on the context.

Make the awaited task wait, with a `TaskCompletionSource` for example: after a task that is already done, `ConfigureAwait` does
nothing. In a method with several awaits, test one at a time and have the earlier ones done.
[More on killing ConfigureAwait mutants](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/configure-await.md).
