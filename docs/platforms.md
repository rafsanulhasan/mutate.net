# MAUI, browser WebAssembly and target frameworks

mutate.net mutates C# and F# projects for any target framework that the .NET 10 or .NET 11 SDK builds. What limits a run is
where the *tests* can run: mutate.net starts them again and again, so they must run as a program on your machine, or inside
WebAssembly under Node.js.

| Your tests target | Runs on | How |
| --- | --- | --- |
| `net10.0`, `net11.0` | Windows, Linux, macOS | Warm test processes, as for any project |
| `net11.0-windows10.0.19041.0` and other Windows frameworks | Windows | The same |
| `net11.0-browser` (`browser-wasm`) | Where Node.js 22 or newer is | Inside WebAssembly, a process for each mutant ([below](#tests-that-run-inside-webassembly)) |
| `net11.0-android`, `net11.0-ios`, `net11.0-maccatalyst`, `net11.0-tvos` | Not possible yet | These need a device or an emulator |

The *app* may target all of them. It only needs one framework that the tests can use too.

## Which framework is mutated

A project with several target frameworks is compiled once for each of them, and `#if ANDROID` or a file in
`Platforms/iOS` is in only one of the results. mutate.net mutates the one your tests load: it builds the test project, looks
at the copy of the assembly beside the tests, and compiles the mutants for that framework. The run says so:

```text
<your app>: mutated for net11.0; code that only net11.0-android, net11.0-ios compiles has no mutants
```

A test project with several frameworks is built for the first of these that your machine can run: the newest without a platform, a Windows
one on Windows, the browser. To choose others:

```powershell
dotnet mutate --framework net10.0                       # one
dotnet mutate --framework net10.0 --framework net11.0   # both, in one report
dotnet mutate --framework all                           # every one that has a runtime here
```

In [mutate.json](configuration.md) it is `"targetFrameworks": ["net10.0", "net11.0"]`.

### Several frameworks in one report

Each framework gets its own mutants and its own test runs, so two frameworks take about twice as long as one. In the report, the same change in the same
place counts once:

- It is killed when the tests of any framework kill it.
- Where the frameworks disagree, its reason says how: `net11.0: Killed; net10.0: Survived`.
- Code that only one framework compiles is there too.

The same happens without the option when two test projects load different builds of a library, such as one for .NET 10 and one
for .NET 11. A test project that has none of the frameworks asked for runs for its own, and the run says so. A framework
that no test project has stops the run.

## MAUI

Neither the Bank, the Calculator nor mutate.net itself has a MAUI app, so this part has no example from them.

| Platform | Shared code (view models, services, XAML pages) | Code only for the platform | Tried |
| --- | --- | --- | --- |
| Windows | Yes | Yes, with tests for the Windows framework | Windows 11 |
| Android, iOS, Mac Catalyst | Yes, through `net11.0` | No | The shared code, on Windows and Linux; no device |
| Linux | Yes, through `net11.0` | MAUI has no Linux platform of its own | Linux x64 |

A new MAUI project targets devices only, and no test project can reference it. Give it `net11.0` as well, as Microsoft's
[unit testing guide](https://learn.microsoft.com/dotnet/maui/deployment/unit-testing) does, and make it a program only for the others:

```xml
<TargetFrameworks>net11.0-android;net11.0</TargetFrameworks>
<TargetFrameworks Condition="!$([MSBuild]::IsOSPlatform('linux'))">$(TargetFrameworks);net11.0-ios;net11.0-maccatalyst</TargetFrameworks>
<TargetFrameworks Condition="$([MSBuild]::IsOSPlatform('windows'))">$(TargetFrameworks);net11.0-windows10.0.19041.0</TargetFrameworks>
<OutputType Condition="'$(TargetFramework)' != 'net11.0'">Exe</OutputType>
```

The test project is a normal one for `net11.0`, with `<UseMaui>true</UseMaui>` if the tests use MAUI's own types. Then run
mutate.net as for any project:

```powershell
dotnet mutate --project <your app> --test-project <its test project>
```

- XAML pages can be created in such a test, once the app is: `new App()` first, for its resources. There is no window, so nothing is
  drawn, and what needs a platform (`Preferences`, `SecureStorage`, a handler) throws. Put it behind an interface, as for
  unit tests.
- XAML itself has no mutants; the C# of the pages has.
- The MAUI workloads must be installed, since the SDK reads all frameworks of the app: `dotnet workload install maui`, or
  `maui-android` on Linux.

### Code for Windows

Let the test project target the app's Windows framework, on its own or beside `net11.0` (then add `--framework all` for both). It needs one more setting, or its build
stops at duplicate images:

```xml
<TargetFramework>net11.0-windows10.0.19041.0</TargetFramework>
<EnableMauiImageProcessing>false</EnableMauiImageProcessing>
```

Leave `UseMaui` out of it: MAUI then makes the test project a `WinExe`, which xUnit v3 refuses.

### Code for Android, iOS and Mac Catalyst

Code under `#if ANDROID` or in `Platforms/` has no mutants. Its tests need an emulator or a device (iOS and Mac Catalyst
a Mac as well), and a run needs hundreds of test runs. Keep that code thin and the logic in shared code.

## Apps for the browser

An app for the browser (`Microsoft.NET.Sdk.WebAssembly`, or Blazor WebAssembly) with tests for `net11.0` needs nothing special when
its framework is `net11.0`: the tests load the app's assembly as any other. For Blazor components, see [blazor.md](blazor.md).

If a library targets `net11.0-browser` besides `net11.0`, tests for `net11.0` cover all but the browser's own code. For that:

### Tests that run inside WebAssembly

A test project for `net11.0-browser` is published for WebAssembly, and its tests run there, under Node.js. This covers
`#if BROWSER`, 32-bit pointers and one thread. It needs MSTest 4.4 or newer, whose platform runs in a browser:

```xml
<Project Sdk="Microsoft.NET.Sdk.WebAssembly">
  <PropertyGroup>
    <TargetFramework>net11.0-browser</TargetFramework>
    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
    <OutputType>Exe</OutputType>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MSTest.TestFramework" Version="4.5.3" />
    <PackageReference Include="MSTest.TestAdapter" Version="4.5.3" />
  </ItemGroup>
</Project>
```

[tests/fixtures/Wasm](../tests/fixtures/Wasm) is a whole example, with the `Program.cs` that starts the tests, a C# and an F# library.

- **Speed.** Each mutant starts the runtime anew, about half a second. Several run at once.
- **Coverage.** mutate.net knows which mutants the suite reaches, not which test reaches them, so each mutant gets the whole
  suite, up to the first failure. `--test-filter` works.
- **Hit limit and timeout** work as elsewhere.
- **No page.** Node.js has no `document`. Tests that touch the page need a real browser, for example with [Playwright](playwright.md).
- **Node.js** is `node` on the path, or the file that `MUTATE_NODE` names. Tried with 22.24, 24.11 and 26.15; .NET 11 does not start on 20.
- xUnit v3, NUnit and TUnit inside WebAssembly are untested.

This is not [`--wasm`](wasm.md), which changes the compiled WebAssembly of Rust, C and C++. Here the C# or F# is mutated, and
WebAssembly is where it runs.
