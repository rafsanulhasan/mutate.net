# Blazor components and bUnit

mutate.net mutates Blazor components, `.razor` files included, and runs their [bUnit](https://bunit.dev) tests like any
other tests. There is nothing to configure: point it at the project that holds the components.

```sh
cd samples/Bank/csharp
dotnet mutate --project src/Bank.Operations
```

The tests run on Microsoft.Testing.Platform or VSTest as usual. bUnit 2 with xUnit v3 is what was tried; both the .NET 10 and
.NET 11 SDKs work.

## What is mutated

**The C# in `.razor` files** gets every C# mutator: `@code` blocks, the conditions and bodies of `@if`, `@foreach` and
`@switch`, attribute expressions, event lambdas and output expressions. Code-behind (`.razor.cs`) and components
written as plain classes were mutated before and still are.

**The markup** gets the `blazor.*` mutators below. They change what the component renders or how it reacts, which is
what a bUnit test looks at: `Find(...).Click()` throws when the handler is gone, and `MarkupMatches`, `TextContent` and
`HasAttribute` see missing output.

Mutants are reported at their line and column in the `.razor` file. File globs match that file too:

```sh
dotnet mutate --mutate '**/*.razor'
dotnet mutate --mutate '!Pages/**/*.razor'
```

A `mutate.json` with `"mutate": ["**/*.cs"]` leaves the `.razor` files out; add `"**/*.razor"` to mutate them.
`dotnet mutate init` writes both when the project has `.razor` files.

## The mutators

| Id | Profile | Change |
| --- | --- | --- |
| `blazor.remove-event-handler` | default | Removes `@onclick="Save"`, or an `EventCallback` parameter of a component (`OnValidSubmit="Submit"`). |
| `blazor.remove-event-modifier` | default | Removes `@onclick:preventDefault` or `@onclick:stopPropagation`. With a value (`="true"`), `bool.*` flips it instead. |
| `blazor.bind-one-way` | default | `@bind` still shows the value, but an edit is no longer written back. |
| `blazor.skip-bind-after` | default | The `@bind:after` callback is not called. |
| `blazor.remove-parameter` | default | Does not pass a parameter to a component, so its default applies. |
| `blazor.remove-child-content` | default | Does not pass child content, or another `RenderFragment`, to a component. |
| `blazor.remove-ref` | default | Does not set the `@ref` field. |
| `blazor.remove-output` | default | Does not render `@expression`. |
| `blazor.remove-attribute` | default | Removes an attribute whose value has C# in it (`disabled="@busy"`), the value `@bind` shows, or `@attributes`. |
| `blazor.skip-callback` | default | `Changed.InvokeAsync(x)` → `Task.CompletedTask`, where it is returned or passed on. `await Changed.InvokeAsync(x);` is removed by `statement.remove-expression`. |
| `blazor.skip-state-has-changed` | default | `InvokeAsync(StateHasChanged)` → `InvokeAsync(() => { })`. `StateHasChanged();` is removed by `statement.remove-void-call`. |
| `blazor.should-render-true`, `blazor.should-render-false` | default | An override of `ShouldRender` returns `true` or `false`. |
| `blazor.remove-markup` | strong | Removes static text or elements. |
| `blazor.remove-static-attribute` | strong | Removes a plain HTML attribute (`class="total"`, `role="status"`). |
| `blazor.remove-key` | strong | Removes `@key`. |
| `blazor.remove-render-mode` | strong | Removes `@rendermode`. |

The strong ones are opt-in because few tests check every label, class and key. `--mutator-profile strong` turns them on
with the other strong mutators, `--include-mutator blazor.remove-markup` one at a time, and `--exclude-mutator blazor.*`
turns all of them off. `skip-callback`, `skip-state-has-changed` and `should-render-*` also apply to `.cs` files.

## Leaving code out

In `@code`, use the [usual comments](leaving-mutants-out.md). In markup, use a Razor comment on the line above, on the same line, or around several lines:

```razor
@* mutate-disable-next-line blazor.remove-output -- shown for debugging only *@
<small>@_renders</small>
```

## How it works

Razor compiles a `.razor` file to C# with a source generator, and marks the code it copied from the file with `#line`.
mutate.net places its mutants in that generated C#, in the same single build as all others. It touches only code that
maps back to the file and whose text is really there, plus the render tree calls that stand for markup. Tags, attribute
names and static text have no `#line`, so they are looked up in the `.razor` file; markup that cannot be found is not
mutated rather than reported at the wrong place.

## Limits

- Changes that only a browser notices are not here: Playwright tests turn those on ([playwright.md](playwright.md)).
- `.cshtml` files (Razor Pages and MVC views) have mutators of their own: [razor-pages.md](razor-pages.md).
- `@bind:set` has no mutator of its own. The method it names is mutated as C#.
- For a generic component whose type argument is inferred, such as `<CascadingValue Value="x">`, parameters are mutated
  but its child content is not.
- Two components on one line with the same static text can have a static-markup mutant reported at the first of them.
- All the markup of a component is one method, so an edit to it tests all of that component's markup mutants again. Mutants in `@code` methods
  keep their results.
- Some mutants are equivalent more often than others: `StateHasChanged` inside an event handler, where Blazor renders
  anyway, and `@key` on a list whose items hold no state.
