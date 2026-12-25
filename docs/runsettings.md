# `.runsettings` files

C# and F# tests that need a [`.runsettings` file](https://learn.microsoft.com/visualstudio/test/configure-unit-tests-by-using-a-dot-runsettings-file)
get it in mutate.net too, on VSTest and on Microsoft.Testing.Platform (MTP).

## Which file is used

From strongest to weakest:

1. `--runsettings <file>` (or `--settings <file>`), for every test project of the run.
2. `"runSettings"` in [`mutate.json`](configuration.md), relative to that file.
3. The file that the test project names itself:
   - `VSTestSetting` or `RunSettingsFilePath`, in the project or in a `Directory.Build.props`.
   - On MTP, `--settings <file>` in `TestingPlatformCommandLineArguments` comes first.

`--runsettings none` or `"runSettings": "none"` uses no file. The run prints the file it uses. A file that does not exist or is not valid stops the run.

A file that is only called `.runsettings` and lies beside the solution is not picked up, as in `dotnet test`. Visual Studio does that when its
option is on. Pass it with `--runsettings`.

On MTP, `dotnet test` itself ignores `RunSettingsFilePath`, and mutate.net does not. If your tests must run without the file there, use `--runsettings none`.

## What applies

| Setting | Effect |
|---|---|
| `EnvironmentVariables` | Set in every test process. mutate.net's own variables cannot be replaced. |
| `TestCaseFilter` | Selects the tests. With `--test-filter`, a test must match both. |
| `TestRunParameters` | Passed to the tests. |
| `MSTest`, `NUnit`, `xUnit` and other sections | Passed to the framework's adapter, which reads them as in `dotnet test`. |
| `TestAdaptersPaths` | VSTest only: more folders with adapters, relative to the file. |
| `ResultsDirectory` | No effect: results go to the sandbox, which is deleted after the run. |
| `LoggerRunSettings`, `DataCollectionRunSettings`, `InProcDataCollectionRunSettings` | No effect: no loggers, coverage or blame during mutation testing. |
| `TestSessionTimeout`, `TargetPlatform`, `DotNetHostPath` | No effect. Each mutant has its own time limit (`--timeout-ms`, `--timeout-factor`). |
| `MaxCpuCount` | No effect. Use `--concurrency`. |

`--verbose` lists which settings of the file are left out.

xUnit v3 and TUnit on MTP, and any framework in browser WebAssembly, do not read `.runsettings` files. For them only the environment variables and the `TestCaseFilter` have an effect,
and the run says so.

Changing the file runs every mutant again instead of reusing earlier verdicts.
