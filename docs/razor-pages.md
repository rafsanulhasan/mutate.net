# Razor Pages and MVC views

mutate.net mutates `.cshtml` files, both their C# and their markup, and the handlers of Razor Pages. There is nothing to
configure: point it at the web project (or the Razor class library) that holds the pages.

```sh
cd samples/Bank/csharp
dotnet mutate --project src/Bank.BackOffice -t tests/Bank.BackOffice.Tests
```

The tests that see these mutants ask a page over HTTP and look at the answer, usually with `WebApplicationFactory<Program>`. Unit tests of a
page model reach the mutants in its handlers. .NET 10 and .NET 11 give the same mutants and verdicts on the pages that were tried.

## What is mutated

**The C# in `.cshtml` files** gets every C# mutator: `@{ }` and `@functions` blocks, the conditions and bodies of `@if`, `@foreach` and
`@switch`, output expressions and attribute values. Page models (`.cshtml.cs`) were mutated before and still are.

**The markup and the page handlers** get the `razorpages.*` mutators below. They change what the page shows, where its links and forms go, and
how a handler answers.

Mutants are reported at their line and column in the `.cshtml` file. File globs match that file too:

```sh
dotnet mutate --mutate '**/*.cshtml'
dotnet mutate --mutate '!Pages/Shared/**/*.cshtml'
```

A `mutate.json` with `"mutate": ["**/*.cs"]` leaves the `.cshtml` files out; add `"**/*.cshtml"` to mutate them.
`dotnet mutate init` writes both when the project has `.cshtml` files.

## The mutators

| Id | Profile | Change |
| --- | --- | --- |
| `razorpages.remove-output` | default | Does not render `@expression`. |
| `razorpages.encode-raw` | default | `@Html.Raw(x)` → `@x`, so the HTML in it shows as text. |
| `razorpages.remove-attribute` | default | Removes an attribute whose value has C# in it (`class="@(account.Balance < 0m ? "overdrawn" : null)"`). |
| `razorpages.remove-partial` | default | Does not render `<partial>`, a view component or `@await Html.PartialAsync(...)`. |
| `razorpages.remove-section` | default | Does not define a `@section`. |
| `razorpages.skip-tag-helper` | default | Renders the element without its tag helpers: a link without `href`, a form without its action and antiforgery token, an input without name and value. |
| `razorpages.remove-tag-helper-attribute` | default | Does not set one attribute of a tag helper (`asp-route-id="@Model.Id"`). An element with only one gets `skip-tag-helper` alone. |
| `razorpages.skip-redirect` | default | `RedirectToPage("Index")` → `Page()`: no redirect after a post. Also `Redirect`, `LocalRedirect` and the other `RedirectTo...` methods. |
| `razorpages.redirect-instead-of-page` | default | `Page()` → `RedirectToPage()`: what was typed, and the validation errors, are lost. |
| `razorpages.page-instead-of-error` | default | `NotFound()`, `Forbid()`, `BadRequest()`, `Challenge()`, `Unauthorized()` and `StatusCode(...)` → `Page()`. |
| `razorpages.remove-route-values` | default | `RedirectToPage("Edit", new { id })` → `RedirectToPage("Edit")`. |
| `razorpages.remove-text` | strong | Removes static text. |
| `razorpages.remove-static-attribute` | strong | Removes a plain HTML attribute (`role="status"`). |
| `razorpages.skip-encoding` | strong | `@x` → `@Html.Raw(x)`. A test kills it when it shows a value with `<` or `&` in it, as a test against script injection does. |

The strong ones are opt-in, because few tests check every label and class. `--mutator-profile strong` turns them on with the other strong
mutators, `--include-mutator razorpages.skip-encoding` one at a time, and `--exclude-mutator razorpages.*` turns all of them off.

The views of MVC controllers get the markup mutators too. The four handler mutators are for page models only.

## Leaving code out

In C#, use the usual comment. In markup, use a Razor comment on the line above:

```razor
@* mutate-disable-next-line razorpages.remove-output -- shown for debugging only *@
<small>@Model.TraceId</small>
```

## The Bank's back office

`samples/Bank/csharp/src/Bank.BackOffice` is a small Razor Pages module of the Bank: a customer list with a search, a page per customer and a form
to register one, at `/backoffice/customers`. Its 7 tests ask the pages over HTTP. One run with the default profile (the code of preview8,
.NET SDK 11.0.101, tests on .NET 10) gave 132 mutants: 89 killed, 40 survived, 3 not covered, and no timeouts or compile errors. 53 of
them are `razorpages.*`: 32 killed, 20 survived, 1 not covered.

The tests are few on purpose, so the survivors show what such a report tells you: nothing checks that a label belongs to its input, that an
overdrawn account is marked, or that the menu's links work.

## How it works

Razor compiles a `.cshtml` file to C# with a source generator, and marks the code it copied from the file with `#line`. mutate.net places its
mutants in that generated C#, in the same single build as all others. Static text and attribute names have no `#line`, so they are looked up in the
`.cshtml` file; markup that cannot be found is not mutated rather than reported at the wrong place.

## Limits

- Pages have to be compiled in the build, which is the default. Pages compiled at run time
  (`AddRazorRuntimeCompilation`) are not supported.
- `_ViewImports.cshtml` has nothing to mutate. `@RenderBody()` and `@RenderSection()` are left alone, because a layout without them throws on every page.
- `asp-for` is not removed on its own: the tag helper throws without it. `skip-tag-helper` covers it.
- Attributes such as `[BindProperty]`, `[Authorize]` and `[ValidateAntiForgeryToken]` cannot be switched at run time, so they are not mutated.
- The mutators for what only a browser notices (`playwright.page.*`) are for `.razor` files. `playwright.server.*` works on the C# of a Razor Pages project.
- Some mutants change nothing: ASP.NET Core fills a missing route value from the current address, so on `/customers/{id}` a form or redirect
  back to the same page works without `asp-route-id` or `new { id }`.
- All the markup of a page is one method, so an edit to it tests all of that page's markup mutants again.
- Tested with Razor Pages and tests over HTTP. Views of MVC controllers compile to the same code, but no MVC sample was mutated.
