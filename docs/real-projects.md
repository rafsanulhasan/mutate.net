# Real projects

mutate.net's samples are small and written for it. This page says what it does on well-known open-source .NET projects, each at a fixed revision: whether it loads the
project, finds its tests, reaches the end, and gives every mutant the same verdict when it runs twice.

## Results

Linux, 4 virtual processors, 4 test hosts, .NET 10 target, the code of Preview 9:

The table comes with the last runs.

Windows 11, 8 of 16 logical processors, 8 test hosts, below-normal priority, on a PC that was in use, so take its times as approximate:

The table comes with the last runs.

- **Mutants** counts everything that was found, also what cannot be compiled or was left out by the project's own comments.
- **Same verdicts twice** treats killed, hit limit and confirmed timeout as one verdict, because [all three count as killed](loop-detection.md).
- **Score** is mutate.net's own; the projects never aimed for it. Stryker.NET and Mutato make other mutants, so their scores cannot be compared one to one.
- **Memory** is the peak of the whole process tree: shared pages counted once on Linux, the sum of the working sets on Windows.

## Verdicts that differ

Polly on Linux: 3 of 2,006.

- One removes `CancellationToken = default` from `ResilienceContext.Reset`. The test `Return_EnsureDefaults` gives an object back to a pool that all tests share, looks at it afterwards, and tries again
  for 60 seconds when it is not clean. With the mutant that test nearly always runs into the time limit, but if another test takes the object in that moment and sets the token itself, it passes.
- One replaces `Interlocked.CompareExchange` with a plain read and write in `ObjectPool`. That makes a race, and whether a test sees it is chance. No tool can give it a stable verdict.
- Two sit in `Debug.Assert(delay >= TimeSpan.Zero)`. A few of Polly's tests call `Trace.Listeners.Clear()`, and after that no assertion fails in the same process. The mutants survived when
  such a test had run before in the same test host. That was a wrong verdict, and it is fixed: [these mutants get a fresh process](static-mutants.md#what-counts-as-static).

Mapster: none of 4,689 now, 206 before two fixes. Its mapping rules live in static settings that its tests change, and that made two kinds of wrong verdicts:

- Some of its tests fail once certain other tests have run before them. mutate.net orders the tests by speed, so those failed with any mutant, and it counted that as a kill. More than 250
  mutants were counted as killed that way. Now a kill counts only when [the test passes without the mutant in the same order](static-mutants.md#how-they-are-tested).
- A few mutants survived because an earlier test had already filled the settings that they would have changed. Now such a survivor runs once more in a fresh process.

YamlDotNet: 2 of 10,912 now, 20 before the fixes. A pool of objects is shared by all tests, and that made about 10 mutants count as killed
although no test finds them ([why](static-mutants.md#how-they-are-tested)).

A sample of 100 of Mapster's verdicts, 40 killed and 60 survived, was then checked against the same edits made by hand in the source: 99 were right, and one edit does not compile by hand. The right verdicts cost time here: a run takes
26 to 29 minutes instead of 15, because a mutant that really survives runs every test.

## What the projects need

- **MoreLINQ** asks in `global.json` for an SDK that few machines have. The script lets it use a newer one, and turns off a style rule that only the newer SDK has.
- **YamlDotNet** needs its git submodule `YamlDotNet.Test/yaml-test-suite`.
- **Scriban** runs without its test class `TestAot`, in all three tools. Its one test publishes another project with `dotnet publish` for several seconds and never runs the
  mutated code, but every mutant that all tests cover would wait for it.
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
