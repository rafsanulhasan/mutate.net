# JavaScript and TypeScript test runners

mutate.net runs JavaScript and TypeScript tests with every runner StrykerJS supports. Vitest and Jest came with the
first previews; the others are new in 1.0.0-preview7.

| Runner | Checked with | How mutants run | Per-test coverage |
| --- | --- | --- | --- |
| `vitest` | Vitest 5 | Warm process | Yes |
| `jest` | Jest 30 | Warm processes | Yes |
| `mocha` | Mocha 8.2 to 12 | Warm worker process | Yes |
| `jasmine` | Jasmine 4 to 7 | Warm worker process | Yes |
| `karma` | Karma 6 with Jasmine, Mocha and QUnit; Angular 19 and 22 | One server and one browser stay open; the page reloads per run | Yes with Jasmine and Mocha |
| `cucumber` | Cucumber 9 to 13 | Warm worker process | Yes, per scenario |
| `tap` | node-tap, `node:test`, tape | A Node.js process per test file | Yes, per test file |
| `command` | `npm test` | The whole command, once per mutant | No |

## Choosing the runner

The runner is found from `package.json`: the first of Vitest, Jest, Karma, Mocha, Jasmine, Cucumber and Tap (or tape)
that the project depends on. Without one, a `node --test` test script means `tap`, and any other test script means
`command`. `--test-runner` (`testRunner` in mutate.json) overrides it:

```powershell
dotnet mutate --project web/payments/package.json                                  # found from package.json
dotnet mutate --project web/payments/package.json --test-runner cucumber           # when the project has more than one
dotnet mutate --project web/payments/package.json --test-command "npm run test:unit"
```

| Option | mutate.json | For | Meaning |
| --- | --- | --- | --- |
| `--test-runner` | `testRunner` | all | The runner, by the names above |
| `--test-runner-config` | `testRunnerConfig` | mocha, jasmine, karma, cucumber | The runner's config file; default: the one the runner finds itself |
| `--test-command` | `testCommand` | command | The shell command (default `npm test`); setting it selects this runner |
| `--test-files` | `testFiles` | tap | Globs of the test files; default: test folders and `*.test.*` files |
| `--test-node-args` | `testNodeArgs` | mocha, jasmine, karma, cucumber, tap | Node.js options for the test processes, such as `--import tsx` |

Config files, `package.json` settings and TypeScript loaders (`tsx`, `ts-node`) are the runner's own and are used
as they are.

## What happens to the project

Vitest and Jest take the instrumented code in memory. The other runners read files themselves, so mutate.net writes
an instrumented copy of the project to `.mutate/sandbox` and runs the tests there. `node_modules` is linked, not
copied. Your files are not changed, and the copy is deleted when the run ends. TypeScript files in the copy start with
`// @ts-nocheck`, because instrumented code does not always type-check; use the
[TypeScript checker](typescript-checker.md) to leave out mutants that do not compile.

With Vitest, the test files of a mutant run in mutate.net's order, those likely to kill it first, whatever `sequence` in your configuration says, and the
run ends at the first failure. Node.js keeps the compiled code of Vitest and its environments in `.mutate/node-compile-cache` between runs, because Vitest
starts a process for each test file. Set `NODE_COMPILE_CACHE` to use another folder. It can be deleted at any time.

## Karma and Angular

Karma needs a browser: install one, or set `CHROME_BIN`. An Angular project whose tests run on Karma is started with
`ng test` and the project's own builder, with or without a `karma.conf.js`. Angular projects on Vitest use the Angular
CLI's own setup and have not been tried; `--test-command "npx ng test --watch=false"` is what to try there.

**Give what a template reads an explicit type.** Angular's compiler type-checks templates against the instrumented code, where an
inferred type can be wider than in yours. A run then stops with "Karma stopped before its browser was ready" and a template
error such as `TS2532: Object is possibly 'undefined'`. Write `computed<string>(() => ...)` instead of `computed(() => ...)`,
and type form groups and resources, as [the sample](../samples/Bank/csharp/web/lending) does.

## Limits

- **Jest:** one Jest project per run: with `projects` in the config, only the root project is used. Native ES modules
  (`--experimental-vm-modules`) are not supported.
- **Karma:** only the first browser of the config is used. With a framework other than Jasmine or Mocha, every mutant
  that is reached runs all tests.
- **Tap:** a test file is one test, so a mutant runs whole files, and static mutants are not marked as such.
- **Command:** no coverage, so every mutant runs the whole command and none is reported as `NoCoverage`.
  An endless loop stops at the hit limit when the command runs the code in Node.js 20.16, 22.3 or later (Vitest, Jest,
  Mocha, a plain script); in a browser, or in an older Node.js, it runs into the time limit. Use this runner only when no other fits.
- **Workspaces:** a package of a monorepo that imports another workspace package by name gets the original of that
  package, not the mutated copy. Run mutate.net on each package.
- **Old versions:** Mocha before 8.2, Jasmine before 4 and Cucumber before 9 have not been tried or do not work; the
  command runner covers them.
