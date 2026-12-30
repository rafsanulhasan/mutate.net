# MutateNet.Testing

Helpers for tests that kill mutants, and an attribute that leaves mutants out, from
[mutate.net](https://github.com/rafsanulhasan/mutate.net). No dependencies; works with xUnit, NUnit,
MSTest and TUnit, on .NET and .NET Framework 4.6.1 or later.

```sh
dotnet add package MutateNet.Testing --prerelease
```

## CountingContext

A `SynchronizationContext` that counts the work sent back to it, to test `ConfigureAwait`. This is from the
[Bank sample](https://github.com/rafsanulhasan/mutate.net/blob/main/samples/Bank/csharp/tests/Bank.Application.UnitTests/Statements/StatementServiceContextTests.cs), shortened:

```csharp
[Fact]
public async Task Building_a_statement_does_not_need_the_callers_context()
{
    var account = new Account(Guid.NewGuid(), Guid.NewGuid(), "CUR", "EUR", new DateOnly(2026, 1, 1));
    var stores = new WaitingStores();                         // its tasks are still running when they are awaited
    var context = new CountingContext();

    Task<Result<Statement>> building = context.Call(() => new StatementService(stores, stores).BuildAsync(account.Id, 2026, 6, Token));
    stores.Account.SetResult(account);
    stores.Entries.SetResult([]);
    await building;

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

## ExcludeFromMutationCoverage

Leaves mutants out of a mutate.net run, in C# and F#. On a class, struct, interface, constructor, method, property or event:

```csharp
[ExcludeFromMutationCoverage("string.*", Reason = "The text is for people only.")]
public override string ToString() => $"{Amount:0.00} {Currency}";
```

Without names it leaves out every mutant. On the assembly it covers the whole project, or with a `Scope` and a `Target` one namespace,
type or member:

```csharp
[assembly: ExcludeFromMutationCoverage("arith.*", Scope = "type", Target = "~T:Bank.Domain.Money", Reason = "Checked by hand.")]
```

The mutants stay in the reports as ignored, with the reason, outside the score. The compiler does not write the attribute into your
assembly, so nothing of it ships; with `PrivateAssets="all"` on the package reference, your package does not depend on this one either.
[Every way to leave mutants out](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/leaving-mutants-out.md).
