# Performance notes

Measured on `samples/Calculator` (1 source file, 14 mutants), Windows x64, .NET 11, 2026-12-19.
Milestone 1 does not run tests yet: these numbers cover load, generate, place and emit.

## Where the time went (before)

| Phase | Time |
| --- | --- |
| Load (MSBuild design-time build through MSBuildWorkspace) | 1,900 ms |
| Generate | 120 ms |
| Check (bind every mutated file before emitting) | 40 ms |
| Emit | 100 ms |
| **Total** | **~2,200 ms** |

85% of a run was the MSBuild design-time build, which only exists to discover the compiler inputs.

## What changed

1. **Compiler-inputs cache** (`src/Mutate.CSharp/Loading/InputsCache.cs`). After a full MSBuild load the
   inputs (source paths, references, parse and compilation options, analyzer configs, and the source
   generators that actually produced code) are saved to `obj/mutate/<project>.inputs.json`. Later runs
   rebuild the compilation directly: parallel parse, file references, only the generators that matter.
   The cache is used only while its fingerprint matches: the project file, every `Directory.Build.*`,
   `Directory.Packages.props`, `global.json` and `NuGet.config` above it, the restore output, the MSBuild
   properties, the tool build and the set of `.cs` files. If a cached build fails, the run falls back to a
   full MSBuild load once before reporting an error. `--no-cache` forces the full load.
2. **Optimistic emit.** The separate "check" pass bound every mutated file before emitting, then emit bound
   them again. Placement guards make compile errors rare, so the engine now emits once and only rolls back
   (from the emit diagnostics) when it has to.
3. **Start-up.** Tiered PGO is off in both front ends (a run is a short-lived process; about 4% faster).

## After

Standalone `mutate.exe` (self-contained, single-file, ReadyToRun):

| Phase | First run | Repeat runs |
| --- | --- | --- |
| Load | 1,830 ms (MSBuild) | 65 ms (cache) |
| Bind references | 9 ms | 39 ms |
| Generate | 108 ms | 121 ms |
| Emit | 110 ms | 112 ms |
| **Total (in process)** | **2,080 ms** | **~370 ms** |
| **Wall clock** | ~2,200 ms | **~450 ms** |

Repeat runs are about 5x faster. The `dotnet mutate` tool runs the same code under the JIT, so a repeat run
takes about 1.5 s: most of that is JIT-compiling Roslyn.

## What is left, and the next levers

- **Roslyn warm-up** (~230 ms of generate + emit on a tiny project) is mostly one-time binder set-up and
  does not grow with project size; on large projects generate and emit run file-parallel.
- **The `dotnet mutate` tool** would get the standalone binary's speed from RID-specific, ReadyToRun tool
  packages (`ToolPackageRuntimeIdentifiers`). That needs the RID packages split from the multi-targeted
  framework-dependent package; it is a packaging change, not a code change.
- **A warm compile server** (like the C# compiler's VBCSCompiler) that keeps Roslyn loaded between runs would
  remove the remaining start-up and warm-up cost in watch-mode or IDE use.
- **First run** stays bound by the MSBuild design-time build. It happens once per change to the project's
  build inputs.

## Milestone 2: running the tests

Same sample, 5 xUnit v3 tests, 8 hosts, 2026-12-19:

| Phase | Time |
| --- | --- |
| Coverage pass (start one host, discover, run each test alone) | 1,750 ms |
| Mutants (8 covered mutants, hosts started on demand) | 810 ms |

Almost all of this is host start-up (an MTP test app takes about 1 s to start and connect). Once a host is
warm, a mutant costs one run request of a few milliseconds. Next steps, in order of expected gain:

- Start fewer hosts when there are few mutants: with 8 mutants, 8 hosts spend more time starting than testing.
- Overlap host start-up with the project load and emit.
- Attribute coverage from one batched run instead of one request per test, once suites of a few thousand
  tests are measured.
