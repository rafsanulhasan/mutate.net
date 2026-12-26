# Samples

Two applications, the same in every language, to try mutate.net on and to measure it with:

- **Calculator** (small): expressions such as `x = 2 * sqrt(9)`, functions, statistics, number bases, variables, a memory
  key and a history.
- **Bank** (large): customers, accounts, transfers with currencies and fees, statements, reports, month end and twelve
  products (deposits, loans and scoring) over in-memory stores. It is made up and has nothing from a real bank.

| | C# | F# | Rust | Go | Python | Java | C | C++ | PHP | TypeScript |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Calculator](Calculator) | `csharp` | `fsharp` | `rust` | `go` | `python` | `java` | `c` | `cpp` | `php` | `typescript` |
| [Bank](Bank) | `csharp` | `fsharp` | `rust` | `go` | `python` | `java` | `c` | `cpp` | `php` | the Angular and React modules, in `csharp/web` |

The ports share the C# version's modules, rules, constants, branches and test cases, so that mutant counts can be compared.
How many each language gets, how fast each run is, and each language's own mutation tool next to it are in
[docs/benchmarks.md](../docs/benchmarks.md#the-two-samples-in-every-language).

## Unit and integration tests

Every version keeps its unit tests (one class or module at a time) apart from its integration tests (services, stores and
whole journeys together). Mutate with the unit tests alone, then with both, to see which surviving mutants the
integration tests kill:

```sh
cd Calculator/csharp
dotnet mutate --project Calculator -t Calculator.UnitTests
dotnet mutate --project Calculator -t Calculator.UnitTests -t Calculator.IntegrationTests
dotnet mutate --project Calculator.Store -t Calculator.ArchitectureTests   # design rules, with NetArchTest
```

| Language | Unit tests | Integration tests | Run the tests |
| --- | --- | --- | --- |
| C#, F# | `*.UnitTests` | `*.IntegrationTests` | `dotnet test` in the folder of the `.slnx` |
| Rust | `tests/unit` | `tests/integration` | `cargo test` |
| Go | `*_test.go` | `*_integration_test.go` | `go test ./...` |
| Python | `tests/unit` | `tests/integration` | `pytest` |
| Java | `*Test` | `*IntegrationTest`, tagged `integration` | `mvn test`; unit tests only: `mvn test -DexcludedGroups=integration` |
| C, C++ | `tests/unit` | `tests/integration`, labelled `integration` | `cmake -S . -B build -G Ninja && cmake --build build && ctest --test-dir build`; unit tests only: `ctest -LE integration` |
| PHP | `tests/Unit` | `tests/Integration` | `composer install`, then `vendor/bin/phpunit`; unit tests only: `--testsuite unit` |
| TypeScript | `test/unit`, `*.spec.ts` in Angular | `test/integration`, `*.integration.spec.ts` in Angular | `npm ci`, then `npm test` |

To mutate Java, C and C++ with the unit tests alone, add `--test-filter "Category!=integration"`; for PHP, `--test-filter Calculator.Tests.Unit` or
`--test-filter Bank.Tests.Unit`.

### Stores

The Calculator also has its state in a store, to try the mutators for [Redux, Fluxor and other stores](../docs/stores.md) on: Fluxor in
`csharp/Calculator.Store`, Elmish in `fsharp/Calculator.Store`, Redux Toolkit in `typescript-store`, Bubble Tea in `go-terminal`, and Yew and
Yewdux in `rust-store`. Each uses the calculator of its language and has its own tests. They are not part of the benchmarks.

### Assembly

The C versions have part of their code in assembly as well, for Linux on x64: the Calculator's arithmetic, statistics and number bases in
GNU assembler, and the Bank's amounts, accounts and product calculators in NASM, in `src/assembly`. `-DASSEMBLY=ON` builds them in place of the same
functions in C, and the same tests run on them:

```sh
cd Calculator/c
cmake -S . -B build-assembly -G Ninja -DASSEMBLY=ON && cmake --build build-assembly && ctest --test-dir build-assembly
dotnet mutate --property ASSEMBLY=ON --mutate "**/*.S"      # in Bank/c: "**/*.asm"
```

See [docs/assembly.md](../docs/assembly.md).

## Other tests

F# has property tests too: `Calculator.PropertyTests` and `Bank.PropertyTests`, with FsCheck.

The C# versions also have tests in a real browser, with Playwright for .NET: `Calculator.PlaywrightTests` for `Calculator.Web` (a
Blazor page for the calculator) and `Bank.PlaywrightTests` for the Blazor module. They need a browser, installed once:
`pwsh bin/Debug/net10.0/playwright.ps1 install chromium` in the folder of the built test project. See
[docs/playwright.md](../docs/playwright.md).

## The C# Bank

| Project | What it is | Tests |
| --- | --- | --- |
| `src/Bank.Domain` | Money, IBANs, accounts, the ledger and a policy per product | `Bank.Domain.XunitV3.Tests` and the same 88 tests on other frameworks, below |
| `src/Bank.Application` | The services | `Bank.Application.UnitTests`, `Bank.Application.IntegrationTests`, `Bank.Architecture.Tests` (NetArchTest and ArchUnitNET) |
| `src/Bank.Infrastructure` | In-memory stores, clock and exchange rates | the integration tests |
| `src/Bank.Contracts` | The API's messages; most of its code is written by source generators | `Bank.Contracts.IL.Tests`, for `--il generated` |
| `src/Bank.Api` | The HTTP API, which also serves the Blazor and Razor Pages modules | `Bank.Api.Tests` |
| `src/Bank.Operations` | **Blazor** module: accounts, bookings and month end | `Bank.Operations.Tests` (bUnit), `Bank.PlaywrightTests` (a real browser) |
| `src/Bank.BackOffice` | **Razor Pages** module: customers, their risk review and registration | `Bank.BackOffice.Tests` (pages over HTTP) |
| `web/lending` | **Angular** module: loan quotes and repayment schedules | Karma and Jasmine, in the same folder |
| `web/payments` | **React** module: transfers | Vitest and Testing Library, in `test` |

The domain's tests exist five times, on different test frameworks and platforms, to show that each finds the same mutants:

| Test project | Framework | Platform |
| --- | --- | --- |
| `Bank.Domain.XunitV3.Tests` | xUnit v3 | Microsoft.Testing.Platform |
| `Bank.Domain.TUnit.Tests` | TUnit | Microsoft.Testing.Platform |
| `VSTest/Bank.Domain.XunitV3.VSTest.Tests` | xUnit v3 | VSTest |
| `VSTest/Bank.Domain.XunitV2.Tests` | xUnit v2 | VSTest |
| `VSTest/Bank.Domain.NUnit.Tests` | NUnit | VSTest |

`dotnet test` uses one platform at a time, picked by `global.json`: run it in `Bank/csharp` for Microsoft.Testing.Platform and in
`Bank/csharp/tests/VSTest` for VSTest. mutate.net finds the platform of each project by itself. xUnit v3 on VSTest is slow
to mutate, because its adapter starts a new process for every run.

```sh
cd Bank/csharp
dotnet mutate --project src/Bank.Domain -t tests/VSTest/Bank.Domain.NUnit.Tests
dotnet mutate --project src/Bank.Application -t tests/Bank.Architecture.Tests
dotnet mutate --project src/Bank.Contracts -t tests/Bank.Contracts.IL.Tests --il generated
dotnet mutate --project src/Bank.Operations -t tests/Bank.Operations.Tests
dotnet mutate --project src/Bank.Operations -t tests/Bank.PlaywrightTests
dotnet mutate --project src/Bank.BackOffice -t tests/Bank.BackOffice.Tests
```

To use the bank, start the API with its demo customers, then the front end you want:

```sh
dotnet run --project src/Bank.Api             # http://localhost:5080/operations for the Blazor module, /backoffice/customers for Razor Pages
cd web/lending && npm ci && npm start         # Angular
cd web/payments && npm ci && npm start        # React
```

Karma needs a browser: install Chrome, or set `CHROME_BIN`.

## The small projects of the end-to-end tests

`tests/fixtures` has a small project for every test framework and runner mutate.net supports. The repository's own
tests mutate those. They are not samples to learn from.
