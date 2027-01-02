# Real projects

mutate.net's samples are small and written for it. This page says what it does on well-known open-source .NET projects, each at a fixed revision: whether it loads the
project, finds its tests, reaches the end, and gives every mutant the same verdict when it runs twice.

## Results

Linux, 4 virtual processors, 4 test hosts, .NET 10 target, the code of Preview 9:

| Project | Revision | Loads | Tests found | Mutants | Finishes | Same verdicts twice | Score | Time | CPU time | Memory |
| --- | --- | --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: |
| [Scriban](https://github.com/scriban/scriban) | `f6b75de` | yes | 1,731 | 21,355 | 3 of 3 runs | yes | 66.0% | 27 min 44 s | 5,919 s | 11,589 MB |
| [YamlDotNet](https://github.com/aaubry/YamlDotNet) | `96e9509` | yes | 2,153 | 10,912 | 3 of 3 runs | yes | 66.3% | 33 min 45 s | 7,356 s | 2,504 MB |
| [Mapster](https://github.com/MapsterMapper/Mapster) | `cbc1e5f` | yes | 368 | 4,689 | 3 of 3 runs | yes | 66.0% | 25 min 32 s | 5,644 s | 3,710 MB |
| [Polly](https://github.com/App-vNext/Polly) | `63b0c8b` | yes | 746 | 2,006 | 5 of 5 runs | no: up to 3 differ | 85.3% | 13 min 57 s | 892 s | 1,892 MB |
| [MoreLINQ](https://github.com/morelinq/MoreLINQ) | `d217ab1` | yes | 2,376 | 4,665 | 3 of 3 runs | yes | 84.0% | 3 min 51 s | 684 s | 3,333 MB |

Windows 11, 8 of 16 logical processors, 8 test hosts, below-normal priority, on a PC that was in use, so take its times as approximate:

| Project | Revision | Loads | Tests found | Mutants | Finishes | Same verdicts twice | Score | Time | CPU time | Memory |
| --- | --- | --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: |
| [Scriban](https://github.com/scriban/scriban) | `f6b75de` | yes | 1,731 | 21,355 | 3 of 3 runs | no: 1 differ | 66.0% | 40 min 25 s | 14,764 s | 12,717 MB |
| [YamlDotNet](https://github.com/aaubry/YamlDotNet) | `96e9509` | yes | 2,153 | 10,912 | 2 of 2 runs | yes | 66.4% | 47 min 41 s | 20,180 s | 6,634 MB |
| [Mapster](https://github.com/MapsterMapper/Mapster) | `cbc1e5f` | yes | 368 | 4,689 | 2 of 2 runs | yes | 66.0% | 37 min 8 s | 11,610 s | 7,969 MB |
| [Polly](https://github.com/App-vNext/Polly) | `63b0c8b` | yes | 746 | 2,006 | 2 of 2 runs | no: 1 differ | 85.2% | 11 min 51 s | 1,047 s | 2,308 MB |
| [MoreLINQ](https://github.com/morelinq/MoreLINQ) | `d217ab1` | yes | 2,376 | 4,665 | 2 of 2 runs | no: 1 differ | 84.0% | 5 min 18 s | 2,111 s | 2,473 MB |

Draft: these Windows rows are from before the last speed work and get new numbers with the last runs.

- **Mutants** counts everything that was found, also what cannot be compiled or was left out by the project's own comments.
- **Same verdicts twice** treats killed, hit limit and confirmed timeout as one verdict, because [all three count as killed](loop-detection.md).
- **Score** is mutate.net's own; the projects never aimed for it. Stryker.NET and Mutato make other mutants, so their scores cannot be compared one to one.
- **Memory** is the peak of the whole process tree: shared pages counted once on Linux, the sum of the working sets on Windows.

## Verdicts that differ

What is left are mutants whose result depends on the timing of threads or on chance. Another run can give them the other verdict, with any tool:

| Project | System | Mutant | Why it changes |
| --- | --- | --- | --- |
| Polly | Linux | `ResilienceContext.cs:97`, `CancellationToken` is not reset | A test looks at an object after it went back to a pool that all tests share, and tries again for 60 seconds. It nearly always runs into the time limit, and passes when another test takes the object at that moment |
| Polly | Linux | `CircuitStateController.cs:177`, the call that starts the scheduled task is removed | The tests check the state while a task runs beside them |
| Polly | Linux | `ExecutionTrackingComponent.cs:35`, `Interlocked.Decrement` becomes a read and a write | The count is wrong only when two calls end at the same moment. Then a test that waits for the count to reach 0 runs into the time limit |
| Polly | Linux | `ObjectPool.cs:31`, the same change to a counter | It survives, and that is right: a wrong count only makes the pool keep fewer objects. In one of five runs a test of Polly that depends on delays (`AddHedging_AttemptNumbers_Are_Incremented`) failed at that moment, and that counted as a kill |

Two more were races between two threads, and Preview 9 finds them every time now ([how](racing-tests.md)): `ResiliencePipelineRegistry.cs:273` in Polly, where `GetOrAdd` becomes a check and
an add, and `DefaultObjectPool.cs:74` in YamlDotNet, a pool from which two threads got the same object.

Mapster had 206 verdicts of 4,689 that differed before four fixes. Its mapping rules live in static settings that its tests change, and that made these kinds of wrong verdicts:

- Some of its tests fail once certain other tests have run before them. mutate.net orders the tests by speed, so those failed with any mutant, and it counted that as a kill. More than 250
  mutants were counted as killed that way. Now a kill counts only when [the test passes without the mutant in the same order](static-mutants.md#how-they-are-tested).
- A test failed because of a mapping that an earlier test had left behind, and a later test removed it before mutate.net checked the test process. Now such a kill is checked at once.
- A few mutants survived because an earlier test had already filled the settings that they would have changed. Now such a survivor, and every verdict in doubt, is judged once more in a
  fresh process.

A sample of 100 of Mapster's verdicts, 40 killed and 60 survived, was then checked against the same edits made by hand in the source: 99 were right, and one edit does not compile by hand.

YamlDotNet had 20 of 10,912 before the fixes. A pool of objects is shared by all tests, and that made about 10 mutants count as killed although no test finds them
([why](static-mutants.md#how-they-are-tested)).

## What the projects need

- **MoreLINQ** asks in `global.json` for an SDK that few machines have. The script lets it use a newer one, and turns off a style rule that only the newer SDK has.
- **YamlDotNet** needs its git submodule `YamlDotNet.Test/yaml-test-suite`.
- **Scriban** runs without its test class `TestAot`, in all three tools. Its one test publishes another project with `dotnet publish` for several seconds and never runs the
  mutated code, but every mutant that all tests cover would wait for it.
  Two of its tests compare an example in its documentation with today's year, so the script writes the current year there.
- The others run as they are.

## What they found

These were fixed in Preview 9 because one of these projects showed them:

- Tests that read files relative to the source tree did not find them, since the test host ran from another folder depth.
- A signed assembly whose version comes from MinVer did not load, because the mutated copy had another version (Polly).
- The second look gave tests with threads 60 seconds each, and a run seemed to stand still (Polly).
- After many timeouts a long run went on with a single test host (Polly).
- The two `Debug.Assert` mutants above (Polly), and the tests that depend on their order (Mapster).
- An object that one mutant left dirty in a pool made the next mutant's first test fail, and that mutant counted as killed (YamlDotNet).
- A thread that one mutant left behind could end the test process during a later mutant, which then counted as a runtime error (YamlDotNet).
- One test nests deeper than a thread on Windows allowed once the mutants were in the parser, so the run stopped before the first mutant (Scriban). Test processes now have the 8 MB stack
  of Linux on every system.
- About one test process in 10,000 failed for no visible reason, and its mutant was a runtime error. Now it gets a second process (YamlDotNet, Scriban).
- After a mutant that filled the memory, the run went on with one or two test hosts until its end (Scriban: 76 minutes before the fix, 45 after it).
- A few mutants collected without end until the system ended test processes, on Linux at 7 GB each, or 50 GB were in use, on Windows. They are stopped at a memory limit now (Scriban).
- A mutant that calls itself without end was killed or a runtime error, depending on which test came first (Scriban). It is a hit limit now, also when it ends the test process.
- One mutant that a test finds survived in one of two runs: the process it was killed in had ended early, and it was judged again in one where an earlier test hid it (Mapster). It gets a
  fresh process now.
- Two mutants that only matter when two threads meet were killed in one run and survived in the next (Polly, YamlDotNet). [Both are found every time now](racing-tests.md).
- On Windows a test process that crashed stayed for 2 to 4 seconds while Windows wrote a report, longer than the time limit of some mutants. It ends at once now.

## Repeat it

```bash
dotnet build src/Mutate.Tool -c Release
python3 bench/run_real_projects.py --results real.jsonl --runs 2
python3 bench/run_real_projects.py --results real.jsonl --table
```

The first command of the script clones the projects of [bench/real-projects.json](../bench/real-projects.json) at their revisions, runs mutate.net twice on each and compares the verdicts; the second writes the
table above. `--only Polly` picks projects, and `--tools mutate mutato stryker` also times the other two tools. It needs git, Python 3, the .NET SDKs that the projects ask for and,
on Windows, PowerShell 7.
