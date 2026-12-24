# Architecture tests (C#)

An architecture test checks the design instead of the behaviour: "the domain does not use the infrastructure",
"handlers are sealed", "repositories are internal". [NetArchTest](https://github.com/BenMorris/NetArchTest) and
[ArchUnitNET](https://github.com/TNG/ArchUnitNET) are the usual libraries. Such a test can pass for the wrong reason: a
rule that looks in a namespace nobody uses any more finds no types, and passes for ever.

mutate.net makes mutants that break the design, one small change each, and runs the architecture tests against them. A
mutant that survives is a design rule that nobody wrote, or one that no longer checks anything.

```text
Killed    arch.reverse-dependency  Shop.Domain.Customer uses Shop.Infrastructure.InMemoryOrderRepository, although Shop.Infrastructure already uses Shop.Domain
Survived  arch.make-public         Shop.Infrastructure.InMemoryOrderRepository is public instead of internal
```

There is nothing to turn on. Tests that use either library are found in the built test assembly, on
Microsoft.Testing.Platform and on VSTest, for a single project and with `--solution`. The run says what it found:

```text
Architecture tests in Shop.Tests: run on their own against 15 arch.* mutants
```

Try it on the sample. Its rule `Repositories_are_internal` is empty on purpose, and `arch.make-public` shows it:

```sh
cd tests/fixtures/Architecture
dotnet run --project ../../../src/Mutate.Tool -f net11.0 -- run --project Shop -t Shop.Tests
```

## The mutators

| Id | Profile | Change | A rule that kills it |
| --- | --- | --- | --- |
| `arch.reverse-dependency` | default | Namespace B uses A, so a type of A also uses B: the lower layer depends on the upper one. | "The domain does not use the application" |
| `arch.sibling-dependency` | default | A type uses a project of the solution that its own project has nothing to do with. | "Modules do not use each other" |
| `arch.unseal` | default | `sealed class` → `class` | "Handlers are sealed" |
| `arch.make-public` | default | `internal` → `public` | "Repositories are internal" |
| `arch.drop-suffix` | default | `OrderHandler` → `Order`, where several types share the suffix. | "Handlers are named ...Handler" |
| `arch.move-namespace` | default | A type with a shared suffix moves to the parent namespace. | "Handlers live in `Application`" |
| `arch.skip-layer` | strong | A uses B and B uses C, so A also uses C. | "The API reaches the database only through the application" |
| `arch.peer-dependency` | strong | A and B both use C but not each other, so A uses B. | "Features do not use each other" |
| `arch.dependent-dependency` | strong | A type uses a project that depends on its own project. | "The core does not know its callers" |
| `arch.package-dependency` | strong | A type uses a package that only other projects use. | "The domain does not use Entity Framework" |
| `arch.drop-interface-prefix` | strong | `IOrders` → `Orders` | "Interfaces start with I" |
| `arch.make-mutable` | strong | A `readonly` field of an immutable type is no longer `readonly`. | "Value objects are immutable" |
| `arch.remove-attribute` | strong | An attribute that several types carry is removed from one of them. | "Controllers carry `[Authorize]`" |

The strong ones come with `--mutator-profile strong`, or one at a time with `--include-mutator arch.skip-layer`. With
`--mutation-level`, the default ones are `Standard` and the strong ones `Advanced`.

**One mutant stands for a group.** A rule covers many types, so a mutant per type would ask the same question many times.
For the changes to one type, types with the same namespace and the same name suffix form a group, and the first type
that is not disabled stands for it ("stands for 16 similar types"). For `arch.drop-interface-prefix` and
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
`Shop`") then fails with no mutant active. Until preview7 such a rule stopped the whole run.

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

A fresh process per mutant costs more than flipping a switch: about **0.3 s per `arch.*` mutant** with 4 hosts on 4
cores, both on the sample (a 7 KB assembly) and on `Mutate.CSharp` (389 KB). On the sample the default profile adds
4.7 s to a 4.5 s run. The figures are in [benchmarks.md](benchmarks.md#architecture-mutants) and
[performance.md](performance.md#architecture-tests).

## Limits

- C# only. In a run over an F# project the architecture tests are left out, and no `arch.*` mutants are made.
- No mutants are made with `--no-test`, or when no test project has architecture tests.
- Types that another assembly in the test output refers to are not renamed or moved, since that assembly would no longer
  load. In a layered solution that leaves the names of a shared project's public types untested.
- Only top-level types are changed.
- Rules about method bodies, method names or parameters have no mutants of their own.
