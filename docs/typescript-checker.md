# TypeScript checker

A mutant that does not type-check would never reach production: `tsc` would refuse it. Without a checker
mutate.net tests it anyway. Vitest and esbuild strip types, so such a mutant usually runs and is killed (or survives,
or has no coverage). The same happens with ts-jest, because mutate.net turns its type check off during a run. Either way
the score counts a mutant that is not a real one. The TypeScript checker, after StrykerJS's
`@stryker-mutator/typescript-checker`, type-checks every mutant first and reports the ones that do not compile as
`CompileError`: they are not tested and are left out of the score, as C#, Rust and Go compile errors already are.

## Turning it on

```powershell
dotnet mutate run -p web/payments/package.json --ts-checker
dotnet mutate run -p web/payments/package.json --checker typescript     # the same
```

or in `mutate.json`:

```json
{ "checker": "typescript" }
```

`--checker none` turns off a checker that mutate.json turns on. It is opt-in, and needs:

- a `tsconfig.json` in the project folder (next to package.json). Its compiler options, files and `include` are
  used as they are; `noEmit` is forced on. A mutated file that the tsconfig leaves out is added with the same options.
- the project's own `typescript` package, in `node_modules` of the project folder or a folder above it. A global
  install is not used, so the check matches the project's TypeScript version. Without it the run stops with
  `'typescript' is not installed in <folder>`.

It works with both engines that find mutants (Rust and Babel) and with every test runner: the checker runs in the
mutate-js engine (`js/src/ts-checker.mjs`) right after the mutants are found, over their text changes, and is
independent of the instrumented code. Mutants in `.js` files are not checked.

## What a run shows

```text
TypeScript checker (typescript 5.9.3): 7 of 46 mutants do not compile and are not tested; 16 checks in 1 files, 1202 ms
...
Timings:
  analyze           209 ms   cpu       33 ms   alloc      0.2 MB
  typecheck        1202 ms
...
Mutants   37: Killed 62.2% (23) · Survived 16.2% (6) · No coverage 21.6% (8)
Not counted as mutants: Timeout 0 · Hit limit 2 · Compile error 7
```

Each rejected mutant's reason in the reports is the first new error, such as
`TS2355: A function whose declared type is neither 'undefined', 'void', nor 'any' must return a value.`

## How it works

1. One long-lived `LanguageService` holds the project's program, built from the tsconfig. Files that do not change
   keep their parsed and bound source files between checks, so a check re-parses only the mutated file.
2. For each file with mutants, the original file is checked once: errors it already has (by code and message) do
   not count against its mutants.
3. The file's mutants are put in batches of up to 64 whose spans do not overlap (a removed block and an expression
   inside it are never in one batch). A batch's mutants are applied together to an in-memory copy of the
   original source (a removed block becomes `{}`, as in the instrumented code) and the file's syntactic and
   semantic diagnostics are read. Only that file's diagnostics are read.
4. A clean batch passes all of its mutants. A batch with errors is split: the mutants the errors point at (the
   error is inside the mutant's new text, or that text is the nearest to it, as for a missing return reported at
   the return type) are checked alone, and the rest are checked again as a batch. When the errors point at
   every mutant of the batch, it is halved instead.
5. A mutant is only rejected by a check of that mutant alone, so batching never rejects a mutant that compiles.

## Measurements

Babel engine, TypeScript 5.9.3, on the shared 4-core test machine while other builds ran (times are noisy).
"Checks" counts every type check, the per-file baseline included.

| Project | Mutants | Rejected | One check per mutant | Batched |
| --- | ---: | ---: | --- | --- |
| tests/fixtures/js-calculator (Vitest) | 46 | 7 | 47 checks, 1.6 s | 16 checks, 1.2 s |
| tests/fixtures/jest-calculator (Jest, @types/jest and @types/node in the program) | 46 | 7 | 47 checks, 2.4 s | 16 checks, 1.8 s |
| 5 generated files of 400 lines (the calculator ten times each) | 2300 | 350 | 2305 checks, 35.1 s | 445 checks, 7.5 s |

On the samples about 1 s is start-up: loading TypeScript and building the first program (lib files, and for Jest
the `@types` packages). After that a check costs from about 10 ms for a small file to 15-30 ms for a 400-line one,
as the whole file is type-checked again; batching cuts the number of checks.

What the samples' scores look like before and after (`--js-engine babel`, either test runner):

| | Killed | Survived | Hit limit | No coverage | Compile error | Score |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| without the checker | 28 | 6 | 2 | 10 | 0 | 63.6% |
| `--ts-checker` | 23 | 6 | 2 | 8 | 7 | 62.2% |

The 7 rejected mutants are the five `block.removal`s of functions with a return type (killed before) and the two
`arrow.to-undefined`s of arrows typed `boolean` and `number` (no coverage before).

## Limits

- Only the mutated file's own errors are read. A mutant that changes an exported type that is inferred (no
  annotation) and so breaks another file is still tested. StrykerJS checks the files that depend on it as well.
- Two mutants of one batch that hide each other's errors would both pass. This takes mutants that cancel each
  other's type change and is rare; `--checker-batch 1` on the engine (`mutate-js instrument --checker typescript
  --checker-batch 1`) checks every mutant alone to compare.
- A tsconfig with only `references` (a solution-style tsconfig) gives no files of its own; mutated files are then
  checked with its top-level compiler options.
- Verdicts are not cached: every run type-checks again.
