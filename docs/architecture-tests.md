# Architecture tests (C#)

An architecture test checks the design instead of the behaviour: "the domain uses no other layer", "services are
sealed", "languages do not use each other". [NetArchTest](https://github.com/BenMorris/NetArchTest) and
[ArchUnitNET](https://github.com/TNG/ArchUnitNET) are the usual libraries. Such a test can pass for the wrong reason: a
rule that looks in a namespace nobody uses any more finds no types, and passes for ever.

mutate.net makes mutants that break the design, one small change each, and runs the architecture tests against them. A
mutant that survives is a design rule that nobody wrote, or one that no longer checks anything. These two are from the
[Bank sample](../samples/Bank/csharp):

```text
Killed    arch.unseal       Bank.Application.CarLoan.CarLoanService is no longer sealed
Survived  arch.drop-suffix  Bank.Application.CarLoan.CarLoanCalculator is named CarLoan, without the suffix Calculator
```

One of the Bank's rules says that services, validators and calculators are sealed. None says that a calculator has to be named
`...Calculator`.

There is nothing to turn on. Tests that use either library are found in the built test assembly, on
Microsoft.Testing.Platform and on VSTest, for a single project and with `--solution`. The run says what it found:

```text
Architecture tests in Bank.Architecture.Tests: run on their own against 250 arch.* mutants
```

## Three projects to try it on

The `arch.*` mutants of all three were run on 2026-12-26, with 4 test processes on 4 cores.

| Project | Its architecture tests | Mutated project | Mutants | Killed | Survived |
| --- | --- | --- | ---: | ---: | ---: |
| [Bank](../samples/Bank/csharp) | [`Bank.Architecture.Tests`](../samples/Bank/csharp/tests/Bank.Architecture.Tests), NetArchTest and ArchUnitNET | `Bank.Application` | 250 | 53 | 197 |
| [Calculator](../samples/Calculator/csharp) | [`Calculator.ArchitectureTests`](../samples/Calculator/csharp/Calculator.ArchitectureTests), NetArchTest | `Calculator` | 1 | 1 | 0 |
| | | `Calculator.Store` | 4 | 1 | 3 |
| mutate.net itself | [`Mutate.Architecture.Tests`](../tests/Mutate.Architecture.Tests), NetArchTest | `Mutate.CSharp` | 133 | 29 | 104 |

The commands below also list the other mutants of the project as not covered, because the architecture tests never run its code. Give the unit tests with a
second `-t` for a full run.

### Bank: layers and product modules

The Bank has a domain, an application layer with one module per product, and an infrastructure. Its rules say that the domain uses no other
layer, that the product modules do not use each other, and that services, validators and calculators are sealed.

```sh
cd samples/Bank/csharp
dotnet mutate --project src/Bank.Application -t tests/Bank.Architecture.Tests
```

```text
Killed    arch.unseal          Bank.Application.CarLoan.CarLoanService is no longer sealed
Killed    arch.drop-suffix     Bank.Application.CarLoan.CarLoanService is named CarLoan, without the suffix Service
Killed    arch.move-namespace  Bank.Application.CarLoan.CarLoanCalculator is in namespace Bank.Application instead of Bank.Application.CarLoan
Survived  arch.drop-suffix     Bank.Application.CarLoan.CarLoanMapper is named CarLoan, without the suffix Mapper
Survived  arch.unseal          Bank.Application.CarLoan.CarLoanQuote is no longer sealed
```

The rules cover services and calculators. No rule names mappers, views and quotes, so 197 mutants survive: either write a rule for them
or decide that their names do not matter and exclude `arch.drop-suffix`.

The strong profile adds the one that breaks the layers. It is killed:

```text
Killed    arch.dependent-dependency  Bank.Application.Accounts.AccountService uses Bank.Infrastructure.Clock of Bank.Infrastructure, a project that depends on this one
```

### Calculator: a small design

Three rules: the calculator does not know its store or Fluxor, its classes are sealed, and so are the actions of the store.

```sh
cd samples/Calculator/csharp
dotnet mutate --project Calculator.Store -t Calculator.ArchitectureTests
```

```text
Killed    arch.unseal          Calculator.Store.ClearHistoryAction is no longer sealed (stands for 7 similar types)
Survived  arch.drop-suffix     Calculator.Store.ClearHistoryAction is named ClearHistory, without the suffix Action (stands for 7 similar types)
Survived  arch.move-namespace  Calculator.Store.ClearHistoryAction is in namespace Calculator instead of Calculator.Store (stands for 7 similar types)
Survived  arch.unseal          Calculator.Store.BusyMiddleware is no longer sealed (stands for 3 similar types)
```

The first survivor shows a rule that is easy to get wrong. "Types whose name ends in `Action` are sealed" cannot see an action that has lost its
`Action`: it is no longer one of the types the rule looks at.

### mutate.net: languages that do not know each other

mutate.net has a core that knows no language, a project per language, and one for the .NET test platforms. The rules say that the core uses none of the others,
and that a language uses neither another language nor the test platforms.

```sh
dotnet mutate --project src/Mutate.CSharp -t tests/Mutate.Architecture.Tests
```

```text
Killed    arch.sibling-dependency  MutateNet.CSharp.Architecture.ArchitectureEngine uses MutateNet.FSharp.FSharpLanguageModule of Mutate.FSharp, another project it has nothing to do with
Killed    arch.sibling-dependency  MutateNet.CSharp.Architecture.ArchitectureEngine uses MutateNet.Mtp.ArchitectureTestRunner of Mutate.Mtp, another project it has nothing to do with
Survived  arch.sibling-dependency  MutateNet.CSharp.Architecture.ArchitectureEngine uses MutateNet.Tree.CompileOutcome of Mutate.Tree, another project it has nothing to do with
```

The second one survived at first. The rule said that a language does not use another language or the command line, and nobody had thought of the
test platforms. Adding them to the rule killed it. The third one stays: `Mutate.Tree` holds what the Java, C, C++ and PHP engines share, and no rule keeps
C# away from it.

## The mutators

| Id | Profile | Change | A rule that kills it |
| --- | --- | --- | --- |
| `arch.reverse-dependency` | default | Namespace B uses A, so a type of A also uses B: the lower layer depends on the upper one. | "The domain uses no other layer" |
| `arch.sibling-dependency` | default | A type uses a project of the solution that its own project has nothing to do with. | "Languages do not use each other" |
| `arch.unseal` | default | `sealed class` → `class` | "Services, validators and calculators are sealed" |
| `arch.make-public` | default | `internal` → `public` | "Mutators are internal" |
| `arch.drop-suffix` | default | `AccountService` → `Account`, where several types share the suffix. | "Month end participants are named ...Service" |
| `arch.move-namespace` | default | A type with a shared suffix moves to the parent namespace. | "Products live in their own namespace" |
| `arch.skip-layer` | strong | A uses B and B uses C, so A also uses C. | "The API reaches the infrastructure only through the application" |
| `arch.peer-dependency` | strong | A and B both use C but not each other, so A uses B. | "Product modules do not use each other" |
| `arch.dependent-dependency` | strong | A type uses a project that depends on its own project. | "The core knows no language" |
| `arch.package-dependency` | strong | A type uses a package that only other projects use. | "The core does not use the C# compiler" |
| `arch.drop-interface-prefix` | strong | `IContractRepository` → `ContractRepository` | "Interfaces start with an I" |
| `arch.make-mutable` | strong | A `readonly` field of an immutable type is no longer `readonly`. | "Value objects are immutable" |
| `arch.remove-attribute` | strong | An attribute that several types carry is removed from one of them. | "Controllers carry `[Authorize]`" |

The strong ones come with `--mutator-profile strong`, or one at a time with `--include-mutator arch.skip-layer`. With
`--mutation-level`, the default ones are `Standard` and the strong ones `Advanced`.

**One mutant stands for a group.** A rule covers many types, so a mutant per type would ask the same question many times.
For the changes to one type, types with the same namespace and the same name suffix form a group, and the first type
that is not disabled stands for it. In the Calculator, `ClearHistoryAction` "stands for 7 similar types". For `arch.drop-interface-prefix` and
`arch.remove-attribute` the namespace alone makes the group. A dependency mutant is made once per pair of
namespaces, or once per other project or package.

## Choosing the tests and the mutants

- `--architecture-tests <expr>` (`"architectureTests"` in mutate.json) names further architecture tests, in the
  [`--test-filter`](../README.md#choosing-tests) syntax. Use it for rules written with plain reflection, and for rules
  that live in a helper assembly outside the test project.
- `--test-filter` applies to architecture tests too.
- `--exclude-mutator arch.*` turns the mutants off. The architecture tests are then left out of the run.
- `// mutate-disable-next-line arch.unseal` above a type leaves that type out; another type of its group stands in.

## How it works

The other C# mutants all sit in one assembly, and a switch turns one on at run time. That cannot work here. An
architecture test reads the assembly file, or its metadata, and never runs the code, so it sees every mutant at once or
none. It also sees mutate.net's own switch types in the assembly, and a rule over every type ("all types live under
`Bank.Application`") then fails with no mutant active. Until preview7 such a rule stopped the whole run.

So architecture tests run on their own:

1. They are left out of the ordinary run. Ordinary mutants do not count them as coverage.
2. Each `arch.*` mutant is a copy of the **original** assembly with one metadata change, made with Mono.Cecil when it is
   needed. Nothing is compiled again. A dependency is added as a `typeof(T)` in a method the type already has.
3. The copy goes into a sandbox, and the project's architecture tests run there in a fresh process, because the
   libraries keep what they read for the life of the process.
4. A test that fails because the changed assembly cannot be loaded gives a runtime error, not a kill.

Verdicts are cached like any other. The key of an `arch.*` mutant holds a hash of the assembly's design (types,
visibility, base types, members, dependencies), because a rule reads all of it: editing a method body keeps the
verdicts, and adding a type or a dependency tests them again.

## Cost

A fresh process per mutant costs more than flipping a switch: about **0.26 s per `arch.*` mutant** with 4 test processes on 4
cores, on the Bank's `Bank.Application` (250 mutants in 65 s) and on `Mutate.CSharp` (133 in 34 s) alike. On the Calculator it is less than a second in all.
The figures are in [benchmarks.md](benchmarks.md#architecture-mutants) and
[performance.md](performance.md#architecture-tests).

## Limits

- C# only. In a run over an F# project the architecture tests are left out, and no `arch.*` mutants are made.
- No mutants are made with `--no-test`, or when no test project has architecture tests.
- Types that another assembly in the test output refers to are not renamed or moved, since that assembly would no longer
  load. In a layered solution that leaves the names of a shared project's public types untested.
- Only top-level types are changed.
- Rules about method bodies, method names or parameters have no mutants of their own.
