# Suggested tests for survivors

A surviving mutant shows a gap in the tests, but writing the test that closes it takes time: you have to work out
which input makes the original and the mutated code behave differently. `report suggest-tests` asks Claude to do that
first draft (JitTest uses an LLM to write tests too, for a git diff). It reads an existing report, so it runs after a normal run and never slows one
down.

```powershell
dotnet mutate                                   # a normal run writes .mutate/mutate-report.json
dotnet mutate report suggest-tests              # up to 10 survivors, written to .mutate/suggested-tests.md
dotnet mutate report suggest-tests --file "**/Savings/*.cs" --max-suggestions 25
dotnet mutate report suggest-tests --mutant 42 --mutant 57
dotnet mutate report suggest-tests --dry-run    # write the prompts instead; nothing is sent
```

## It is opt-in, and it sends code

`dotnet mutate run` sends your code nowhere, unless you turn on the [dashboard](dashboard.md) reporter or live runs, which send the report and the
source to the dashboard that you name. Only `report suggest-tests` talks to the Claude API, and for each mutant it sends:

- the mutant: file, line, mutator, original and mutated code, and how many tests run that code;
- the source file it is in (the whole file up to 400 lines; otherwise 60 lines on each side of the mutant);
- one existing test file as an example of your conventions (its first 250 lines), when one is found.

Run it with `--dry-run` first to see exactly what would be sent: the prompts are written to the output file and
nothing is sent. Don't run it on code that your organization does not allow to be sent to a third-party API.

## Credentials and model

The command uses the official Anthropic SDK, which reads credentials from the environment:

```powershell
ant auth login   # or set ANTHROPIC_API_KEY, ant CLI: https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart
```

`ANTHROPIC_AUTH_TOKEN` works too. The default model is `claude-opus-5-6` (it needs 30-day data retention on your
organization; under zero data retention pass `--model claude-opus-5-5`). `--model <id>` picks another, for example
`claude-sonnet-5-6` for lower cost. Requests run four at a time, at medium effort, and opt in to the API's
server-side refusal fallback, so a declined request in a category with a recommended fallback model is answered by
that model in the same call. Each mutant costs one request; `--max-suggestions` (default 10) caps how many are sent.

## Which mutants

Surviving mutants first, then mutants with no coverage, by project, file and line. `--file <glob>` (relative to the
project, or `project/file`) and `--mutant <id>` (the run id, or the 32-digit key; both repeatable) narrow the list.
Killed, timed-out, ignored and compile-error mutants are never sent.

## The example test file

To make the proposed test fit your suite, the prompt carries one test file. mutate.net looks under the repository
(the nearest folder above the project with a `.git`, else the project's parent folder), skipping `bin`, `obj`,
`node_modules`, `target`, `.mutate` and similar folders, for a file that:

- has the source file's extension (any JavaScript/TypeScript extension for JS/TS),
- has `test` or `spec` in its path (or ends in `_test.go`), and
- names the source file's stem or a type it declares (`class`, `record`, `struct`, `interface`, `type`, `module`, ...).

The file closest to the source wins, then one whose name contains the stem or a declared type, then the one naming
them most often. When none is found the model writes a test for the language's usual framework.

## Output

`.mutate/suggested-tests.md` (or `--output <file>`) has one section per mutant: the change, the example test file,
a sentence on which input tells the original from the mutant, and the test in a code block. A mutant the model judges
equivalent (no test can tell the two apart) is marked "Looks equivalent", with the reason; it is a hint to check, or
to exclude the mutant, not a verdict. `--format json` prints the same as JSON (`verdict`: `test`, `equivalent`,
`error` or `dry-run`, with `explanation` and `code`; a dry run has `prompt` instead of both).

Treat every test as a draft: add it, check that it passes on the original code, and run mutate.net again to see the
mutant killed. The command exits with 0, with 1 when every request failed or the report cannot be
read, and with 2 on bad arguments.
