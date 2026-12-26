# Playwright tests (C#)

A [Playwright for .NET](https://playwright.dev/dotnet/) test drives your app in a real browser. mutate.net (after
preview7, not on NuGet yet) does two things for such tests, with nothing to configure:

```text
Playwright tests found: added the playwright.* mutators for page, server (--exclude-mutator playwright.* turns them off).
Bank.PlaywrightTests: Playwright waits 5 s by default (--playwright-timeout-ms)
```

- It adds mutants that only a browser or an HTTP client notices: a button that is there but cannot be seen or clicked, a
  link that leads nowhere, an error page that answers 200.
- It shortens the time Playwright waits for something that a mutant took away.

The samples have such tests: `Calculator.PlaywrightTests` for `Calculator.Web`, and `Bank.PlaywrightTests` for the Blazor
module of the bank. See [Try it](#try-it).

## Mutators

There are 15 `playwright.*` mutators. The first nine change the app under test. They turn on when a test project's sources
or project file name `Microsoft.Playwright`; no profile or mutation level turns them on.

| Id | Change | A survivor means |
| --- | --- | --- |
| `playwright.page.hide-element` | the element gets `style="display:none!important"` | no test needs to see it |
| `playwright.page.disable-control` | a button, input, select or textarea gets `disabled` | no test clicks or fills it |
| `playwright.page.lose-role` | `<button>` → `<span>`, `<h1>` to `<h6>` → `<div>` | no test finds it by role, as a screen reader does |
| `playwright.page.change-label` | `aria-label`, `aria-labelledby`, `role`, `data-testid`, `placeholder`, `alt`, `title` or `for` → `"mutated"` | no test finds the element by that name |
| `playwright.page.break-link` | `<a href="/functions">` → `<a href="javascript:void(0)">` | no test follows the link |
| `playwright.server.fail-response` | `Results.Ok(x)`, `Json(x)`, `View()`, `Page()`, ... → status 500 | no test looks at the answer |
| `playwright.server.hide-error` | `Results.NotFound()`, `BadRequest()`, `Forbid()`, ... → an empty 200 | no test provokes the error |
| `playwright.server.redirect-home` | `NavigateTo(target)`, `Redirect(target)`, `LocalRedirect(target)` → `"/"` | no test looks where it ends up |
| `playwright.server.allow-anonymous` | `endpoint.RequireAuthorization()` → `endpoint` | no test tries it without signing in |

The page mutators work on `.razor` files, next to the `blazor.*` ones ([blazor.md](blazor.md)). Those remove things, which
a bUnit test notices as well; these leave the element in the page.

The other six change code that uses Playwright itself, such as a library of page objects that has tests of its own. They are
in the default profile and do nothing in code without Playwright:

| Id | Change |
| --- | --- |
| `playwright.api.negate-assertion` | `Expect(x).ToBeVisibleAsync()` ↔ `Expect(x).Not.ToBeVisibleAsync()` |
| `playwright.api.skip-action` | an action that is returned or passed on is not done: `button.ClickAsync()` → `Task.CompletedTask` |
| `playwright.api.opposite-action` | `CheckAsync()` ↔ `UncheckAsync()` |
| `playwright.api.opposite-state` | `IsVisibleAsync()` ↔ `IsHiddenAsync()`, `IsEnabledAsync()` ↔ `IsDisabledAsync()` |
| `playwright.api.other-element` | `locator.First` ↔ `locator.Last` |
| `playwright.api.drop-filter` | `locator.Filter(...)`, `locator.And(x)`, `locator.Or(x)` → `locator` |

`--exclude-mutator playwright.*` turns all of them off, `--exclude-mutator playwright.page.*` one set.
`--include-mutator playwright.*` turns them on for a project whose tests are not recognized.

## Waiting for the browser

A click on a button that a mutant removed fails only after Playwright has waited for it, 30 seconds by default. That is
longer than a mutant used to get, so such mutants ended as timeouts, which do not count as killed. mutate.net changes both
sides:

- **Playwright waits 5 s by default**, as long as its own `Expect`. mutate.net rewrites the copy of
  `Microsoft.Playwright.dll` in its sandbox; your build output and the NuGet cache are not touched.
  `--playwright-timeout-ms <ms>` (`"playwrightTimeoutMs"`) picks another time, and `0` keeps Playwright's 30 s. A time that
  the tests set themselves (`Timeout`, `SetDefaultTimeout`) still applies.
- **A mutant gets at least 45 s** plus 1.5 times its tests' time. `--timeout-ms` sets it.

If a page of your app needs more than 5 s to answer, raise `--playwright-timeout-ms`, or the coverage pass fails.

Both also work for the Playwright tests of an F# project.

## Host the app in the test process

mutate.net switches mutants on inside the test process, so the app has to run there. Since .NET 10 `WebApplicationFactory`
can listen on a real port:

```csharp
private readonly WebApplicationFactory<Program> _app = new();

_app.UseKestrel(0);  // a free port
_app.StartServer();
IPage page = await browser.NewPageAsync(new() { BaseURL = _app.ClientOptions.BaseAddress.ToString() });
```

The free port matters: several test hosts run at once. An app that was started before the run, or is deployed somewhere, has
no mutants in it, and every mutant would survive or be reported as not covered.

## Try it

Install the browser once, from the build output of the test project:

```sh
cd samples/Calculator/csharp
dotnet build Calculator.PlaywrightTests
pwsh Calculator.PlaywrightTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet mutate --project Calculator.Web -t Calculator.PlaywrightTests

cd ../../Bank/csharp
dotnet mutate --project src/Bank.Operations -t tests/Bank.PlaywrightTests
```

One run of each on 4 logical cores (2026-12-24, Playwright 1.63, Chromium). Other work ran on the machine at the same time, so take the
verdicts from this table, not a speed; no other tool was measured. No run had a timeout, a hit limit or a compile error:

| Mutated project | Tests | Mutants | Killed | Survived | Not covered | Of them `playwright.*` |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| `Calculator.Web` | 4 | 98 | 69 | 29 | 0 | 26 of 46 killed |
| `Bank.Operations` | 5 | 239 | 140 | 86 | 13 | 29 of 43 killed |
| `Bank.Api` | 5 | 93 | 33 | 31 | 29 | 2 of 6 killed |

The tests are few on purpose: the survivors show what such a report tells you. A mutant takes seconds here, not milliseconds.

## Limits

- The `playwright.page.*` mutators are for `.razor` files. Razor Pages and MVC views (`.cshtml`) get the `razorpages.*` mutators
  ([razor-pages.md](razor-pages.md)) and the `playwright.server.*` mutants of their C#.
- `TypedResults` are left alone, because their type is part of the endpoint's signature. So is `[Authorize]`: an attribute
  cannot be switched at run time.
- Elements with `@attributes` get no `hide-element`, `disable-control` or `lose-role` mutants.
- Page mutants need a server that renders the component: Blazor Server and static rendering. Code that runs as WebAssembly in the
  browser is outside the test process.
- Checked with Playwright 1.63 and Chromium. If a version of Playwright has other code where the 30 s are, it keeps them, and the
  run says so.
- Tests in a browser are slow. Run `--since main`, or a browser test project apart from the unit tests.
