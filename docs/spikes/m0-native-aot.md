# M0 spike: Native AOT for the standalone `mutate` CLI

Date: 2026-12-19. SDK 11.0.101, Roslyn 5.13.0, Windows x64.

## Question

Can the standalone CLI be a Native AOT binary, given that it hosts Roslyn and MSBuildWorkspace?

## What we tried

1. `dotnet publish src/Mutate.App -r win-x64 -p:PublishAot=true`
   - With warnings as errors the build fails: trim/AOT analysis warnings (IL2104, IL3053) from
     `Microsoft.CodeAnalysis`, `Microsoft.CodeAnalysis.Workspaces`, `Microsoft.CodeAnalysis.Workspaces.MSBuild`,
     `System.Composition.Hosting` and `System.Composition.TypedParts`, plus IL3000 in
     `BuildHostProcessManager` (it locates the build host through `Assembly.Location`).
   - With warnings allowed the binary builds. `mutate list-mutators` starts in about 0.2 s, but `mutate run`
     fails while composing workspace services:
     `CompositionFailedException: Exported contract type 'IAsynchronousOperationListenerProvider' is not assignable from part 'AsynchronousOperationListenerProvider'.`
     MEF composition is reflection-driven and does not survive trimming.
2. Self-contained, single-file, ReadyToRun (`PublishSingleFile` + `PublishReadyToRun`):
   - Works once the `BuildHost-netcore` and `BuildHost-net472` folders are kept out of the bundle
     (`ExcludeFromSingleFile`), because MSBuildWorkspace launches the build host as a separate process
     from files on disk. `src/Mutate.App/Mutate.App.csproj` does this with a small target.
   - Sample run (`samples/Calculator`, 14 mutants): load 2.1 s, generate 0.14 s, place 3 ms, check 40 ms,
     emit 0.13 s, 2.4 s in total. Under the JIT (`dotnet run`), generate takes about 0.66 s, so
     ReadyToRun removes most of the Roslyn warm-up.

## Decision

- The standalone CLI ships as a self-contained, single-file, ReadyToRun app for now (no runtime needed).
- Native AOT stays a goal for a thin launcher only (argument parsing, config, cache lookups), which would
  start the ReadyToRun worker when Roslyn is needed. That is the fallback the design doc named.
- Start-up is a small share of a mutation run, so this does not change the overall speed targets.
- Project loading (an MSBuild design-time build, about 2 s even for a tiny project) was the biggest fixed
  cost. It is now cached; see [../performance.md](../performance.md).

## How to reproduce

```powershell
dotnet publish src/Mutate.App -r win-x64 -c Release -p:PublishAot=true -p:PublishSingleFile=false -p:PublishReadyToRun=false -p:TreatWarningsAsErrors=false -o artifacts/spike-aot
dotnet publish src/Mutate.App -r win-x64 -c Release -o artifacts/mutate
```
