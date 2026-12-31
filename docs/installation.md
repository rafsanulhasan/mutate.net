# Installing mutate.net

Pick the row that fits. They all have the same program and the same options; they differ in what must already be on
the machine and in how much of it you can leave out.

| Install | For | Needs an administrator | Needs .NET | Command | Parts |
| --- | --- | --- | --- | --- | --- |
| [.NET tool](#net-tool) | .NET developers, any OS | No | The .NET 10 or 11 SDK | `dotnet mutate` | All |
| [Windows installer](#windows) (.exe or .msi), winget | Windows x64, and Arm through emulation | No | No | `mutate` | Your choice |
| [Install script](#linux-and-macos-without-root) | Linux with glibc, and macOS 15+; x64 and arm64 | No | No | `mutate` | Your choice |
| [PowerShell script](#powershell) | Windows, Linux and macOS, as the two rows above | No | No | `mutate` | Your choice |
| [One .deb](#one-deb-with-everything) | Debian and Ubuntu, x64 and arm64 | Yes (`sudo`) | No | `mutate` | All |
| [macOS package](#macos-package) (.pkg) | macOS 15+; not tested, not signed | No | No | `mutate` | Your choice |
| [apt](#debian-and-ubuntu) | Debian and Ubuntu, x64 and arm64 | Yes (`sudo`) | No | `mutate` | Your choice |
| [Homebrew](#macos-and-homebrew) | macOS 15+ on Apple silicon and Intel, and Linux | Only to install Homebrew itself | No | `mutate` | Your choice |
| [npm](#npm) | JavaScript and TypeScript projects | No | No | `npx mutate-net` | JavaScript/TypeScript |
| [Archive](#archives) | Anything else, CI images | No | No | `mutate` | All |

> **Status:** the .NET tool is on NuGet. The installers and scripts are files of the
> [GitHub release](https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview8). The packages for winget, apt, Homebrew and
> npm are built and tested but not published yet, so those commands do not work until they are. To build everything
> yourself, see [Building the packages](#building-the-packages).

In a hurry? The [installation guide](../build/installers/installation_guide.md) goes through it step by step, and
[commands.md](../build/installers/commands.md) lists every command and argument of the installers.

"Needs .NET: no" is about running mutate.net itself. Mutating a project needs that project's own tools: the .NET SDK for
C# and F#, Node.js 22.12+ for JavaScript/TypeScript, cargo for Rust, Go 1.24+ for Go, Python 3.10+ with pytest for Python,
a JDK 11+ with Maven or Gradle for Java, CMake 3.15+ and a compiler for C and C++, PHP 8.1+ with PHPUnit for PHP.
Compiled WebAssembly and machine code need nothing on Linux and Windows; on a Mac, machine code from Rust, C and C++ needs `dsymutil` from Xcode's command line tools
or a `.dSYM` folder. LLVM IR needs clang 15+ for C and C++, or cargo with `rustup component add llvm-tools` for Rust.

The [dashboard](dashboard.md) is a program of its own, `mutate-dashboard`. Every installer below can install it too, when you ask for
it: see [Dashboard](#dashboard).

## Choosing the parts

The Windows installers, the install scripts, the macOS package, apt and Homebrew let you choose what is installed. The parts are the same everywhere:

| Group | Part | Name |
| --- | --- | --- |
| **Languages** / .NET | C# | `csharp` |
| | F# (brings C#) | `fsharp` |
| .NET / Test runners | Microsoft.Testing.Platform | `dotnet-runner-mtp` |
| | VSTest | `dotnet-runner-vstest` |
| .NET / Test frameworks | xUnit v2 and v3 | `dotnet-framework-xunit` |
| | NUnit | `dotnet-framework-nunit` |
| | MSTest | `dotnet-framework-mstest` |
| | TUnit | `dotnet-framework-tunit` |
| | bUnit | `dotnet-framework-bunit` |
| | FsCheck and CsCheck | `dotnet-framework-property` |
| | NetArchTest and ArchUnitNET | `dotnet-framework-architecture` |
| **Languages** / JavaScript and TypeScript | The language | `js` |
| JavaScript / Test runners | Vitest | `js-runner-vitest` |
| | Jest | `js-runner-jest` |
| | Karma, Angular included | `js-runner-karma` |
| | `node:test`, node-tap and tape | `js-runner-tap` |
| | Any other test command | `js-runner-command` |
| JavaScript / Test frameworks | Mocha | `js-framework-mocha` |
| | Jasmine | `js-framework-jasmine` |
| | Cucumber | `js-framework-cucumber` |
| **Languages** / Python | pytest | `python` |
| **Languages** / Go | go test | `go` |
| **Languages** / Rust | cargo test | `rust` |
| **Languages** / Java | JUnit and TestNG (experimental) | `java` |
| **Languages** / C and C++ | CTest and GoogleTest, with [assembly](assembly.md) (experimental) | `cpp` |
| **Languages** / PHP | PHPUnit (experimental) | `php` |
| **Languages** / WebAssembly | Compiled modules (`--wasm`), with the runtime for their tests | `wasm` |
| **Languages** / Machine code | Compiled programs (`--native`), Linux and macOS (x64, Arm64) and Windows (x64); not tested on a Mac | `native` |
| **Languages** / LLVM IR | clang and cargo builds (`--llvm`), Linux and macOS only for now | `llvm` |
| **Reporters** | HTML | `reporter-html` |
| | Markdown | `reporter-markdown` |
| | PDF | `reporter-pdf` |
| | Stryker JSON | `reporter-stryker` |
| | TOON | `reporter-toon` |
| | GitHub Actions | `reporter-github` |
| | Dashboard upload | `reporter-dashboard` |
| **Other tools** | Test suggestions (`report suggest-tests`) | `tool-suggest-tests` |
| | TypeScript checker (`--ts-checker`) | `tool-ts-checker` |

- Everything is on unless you leave it out.
- The parts `java`, `cpp`, `php`, `wasm`, `native` and `llvm` are new in preview8. Older installers do not know these names and stop with an error.
- Python, Go, Rust, Java, C and C++, and PHP are a single part each, with their test tools.
- Java, C, C++ and PHP share one engine, which is part of the core, so leaving one of them out saves no space.
- [WebAssembly](wasm.md), [machine code](native.md) and [LLVM IR](llvm.md) are one part each too.
- The JSON report is always there: other commands read it. Without the HTML reporter, a run writes JSON only by default.
- The [dashboard](#dashboard) belongs to the other tools but is a package of its own.

**Leaving out a test runner, a framework or a reporter saves next to no disk space.** Their code is a few kilobytes, or
shared, so it stays on disk and the part only turns it on. What takes space is the core (about 88 MB on Linux x64, with
the .NET runtime), C# (47 MB), F# (48 MB), Go (6 MB), JavaScript (4 MB), Rust and Python (3 MB each), and test
suggestions (15 MB).

A run that needs a part you left out stops and says how to add it:

```text
Bank.Domain.NUnit.Tests.dll: This install of mutate.net has no NUnit support (component 'dotnet-framework-nunit'). Add it: sudo apt install mutate-net-dotnet-framework-nunit
```

## .NET tool

```shell
dotnet tool install --global dotnet-mutate --prerelease
dotnet mutate
```

Per repository: `dotnet new tool-manifest`, then `dotnet tool install dotnet-mutate --prerelease`. `dotnet mutate --version` shows what you have. This package always has
every language.

## Windows

```powershell
winget install RafsanulHasan.MutateNet
winget install RafsanulHasan.MutateNet --custom "/COMPONENTS=csharp,js"   # only these languages
```

Or run `mutate-net-<version>-win-x64-setup.exe` and tick the parts in the tree. It installs for the current user, in
`%LocalAppData%\Programs\mutate.net`, so it needs no administrator, and adds that folder to your PATH: open a new
terminal afterwards. Unattended:

| Switch | Meaning |
| --- | --- |
| `/S` | Silent |
| `/COMPONENTS=<names>` | Only these parts, by the names above; `/COMPONENTS=all` for everything. Without it an upgrade keeps the parts you have, and a first install takes them all |
| `/DASHBOARD` | Install the [dashboard](#dashboard) too, for you only |
| `/NOPATH` | Leave the PATH alone |
| `/D=C:\Tools\mutate` | Another folder. Must come last, without quotes |

A group that `/COMPONENTS` names nothing of is installed whole, and a minus leaves one part out:

| `/COMPONENTS=` | Installs |
| --- | --- |
| `js` | JavaScript with every runner and framework, every reporter and tool; no other language |
| `js-runner-vitest,reporter-html` | JavaScript with Vitest only, the HTML and JSON reports, every tool |
| `csharp,dotnet-framework-xunit` | C# with xUnit only, on either test runner, every reporter and tool |
| `csharp,reporter-json` | C# with everything of .NET but F#, the JSON report only, every tool |
| `all,-rust,-tool-suggest-tests` | Everything but these two |

The groups are the languages, .NET's runners, .NET's frameworks, JavaScript's runners and frameworks together, the
reporters and the other tools. A name that does not exist stops the installer with exit code 2.

To add or remove parts later, run the installer again. Uninstall from Settings > Apps, or with
`winget uninstall RafsanulHasan.MutateNet`; only files the installer put there are deleted.

The installer is not code-signed yet, so Windows SmartScreen can warn when you download and open it by hand.

`mutate-net-<version>-win-x64.msi` is the same for Windows Installer, for an antivirus that blocks the .exe or for deployment tools. It has the
same tree, installs for the current user in the same folder, and does not mix with the .exe: each refuses while the other's install is
there. `msiexec /i <file> /qn` installs silently, and `ADDLOCAL` and `REMOVE` choose the parts, by the names above with `_` instead of `-`:
see [commands.md](../build/installers/commands.md#windows-msi).

## Linux and macOS without root

```shell
curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.sh | sh
curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.sh | sh -s -- --components csharp,js
```

The script installs for the current user and never asks for `sudo`: the program goes in `~/.local/lib/mutate-net`, the
`mutate` command in `~/.local/bin`. If that folder is not on your PATH, the script adds it in your shell's start-up file
(`.bashrc`, `.bash_profile`, `.zshrc`, fish's `conf.d` or `.profile`). It checks the download against `SHA256SUMS`, and needs
only `curl` or `wget`, `tar` and `awk`. Each release has its own script, which installs that version.

| Option | Meaning |
| --- | --- |
| `--components <names>` | Only these parts, with the same names and rules as the Windows installer's [`/COMPONENTS`](#windows): `js-runner-vitest,reporter-html` or `all,-rust`. Without it an upgrade keeps the parts you have, and a first install takes them all |
| `--add <names>`, `--remove <names>` | Change the parts you have |
| `--list` | Show the names |
| `--prefix <folder>` | Another folder than `~/.local` |
| `--no-path` | Leave the shell's start-up file alone |
| `--from <folder or URL>` | Take the archives and `SHA256SUMS` from there, for a machine without internet access or a mirror |
| `--with-dashboard` | Install the [dashboard](#dashboard) too; with `--uninstall`, remove both |
| `--dashboard` | Install only the dashboard |
| `--uninstall` | Remove mutate.net, and the PATH line once the dashboard is gone too |

Run it again to upgrade or to change the parts. Alpine and other Linuxes with musl need the [.NET tool](#net-tool). No Mac was
available to run the macOS programs on.

## macOS package

`mutate-net-<version>-osx-arm64.pkg` (Apple silicon) and `-osx-x64.pkg` (Intel) install what `install.sh` does, in the same place and for you only,
with the parts to tick under **Installation Type**.

**Known limitation:** no Mac was available, so these packages are not tested, and they are not signed or notarized by Apple. macOS
blocks them until you choose **Open Anyway** under System Settings > Privacy & Security. If one does not work, use
[install.sh](#linux-and-macos-without-root).

## PowerShell

```powershell
irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.ps1 | iex
& ([scriptblock]::Create((irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.ps1))) -Components csharp,js -WithDashboard
```

One script for Windows (Windows PowerShell 5.1 or PowerShell 7), Linux and macOS. On Windows it downloads, checks and silently runs the .exe installer;
elsewhere it does the same with `install.sh`. `-Components` follows the rules of `/COMPONENTS`; `-WithDashboard`, `-NoPath`, `-From` and
`-Uninstall` are the options of `install.sh`. `install-dashboard.ps1` installs only the dashboard.

## Debian and Ubuntu

apt installs for the whole machine, so it needs `sudo`; without it, use the [install script](#linux-and-macos-without-root).

```shell
sudo install -d /etc/apt/keyrings
curl -fsSL https://rafsanulhasan.github.io/mutate-apt/mutate-net.gpg | sudo tee /etc/apt/keyrings/mutate-net.gpg > /dev/null
echo "deb [signed-by=/etc/apt/keyrings/mutate-net.gpg] https://rafsanulhasan.github.io/mutate-apt stable main" |
  sudo tee /etc/apt/sources.list.d/mutate-net.list
sudo apt update

sudo apt install mutate-net                          # everything
sudo apt install mutate-net-csharp mutate-net-js     # or some languages, each with its runners and frameworks
sudo apt remove mutate-net-js-runner-karma           # leave out a part you do not want

# Only what you name:
sudo apt install --no-install-recommends mutate-net-js mutate-net-js-runner-vitest mutate-net-reporter-html
```

apt has no tree to tick, so every part is a package: `mutate-net-` followed by its [name](#choosing-the-parts), with
`mutate-net-core` below them and `mutate-net` for all of them. A language recommends its runners and frameworks, and the core
recommends the reporters and tools, which is why apt installs them without being asked and lets you remove any of them.
They need glibc 2.27 or later.

### One .deb with everything

Without the repository, `mutate-net-standalone_<version>_amd64.deb` (or `_arm64.deb`) has every part and the dashboard in one file:

```shell
sudo apt install ./mutate-net-standalone_1.0.0-preview8_amd64.deb
sudo dpkg-reconfigure mutate-net-standalone        # changes your answer about the dashboard
```

It asks whether to run the [dashboard](#dashboard) as a systemd service; without an answer it does not. It takes the place of the packages above:
apt removes them.

## macOS and Homebrew

```shell
brew install rafsanulhasan/mutate/mutate-net
brew install rafsanulhasan/mutate/mutate-net --without-rust --without-reporter-pdf   # leave parts out
```

The full name makes Homebrew 6 trust this one formula; `brew trust` has more on that. The options are `--without-` followed by
a part's [name](#choosing-the-parts); `brew options rafsanulhasan/mutate/mutate-net` lists them. Leaving out a language leaves
out its runners and frameworks. The formula works on Linux too.

No Mac was available to run the macOS build on. The formula is tested with Homebrew on Linux.

## npm

```shell
npm install --save-dev mutate-net
npx mutate-net
```

For JavaScript and TypeScript only, with every JavaScript runner and framework, reporter and tool of the
[list](#choosing-the-parts): npm has no way to choose. It works on Windows, macOS 15+ and Linux with glibc (not Alpine). npm
downloads the program for your platform as a second package, such as `@mutate-net/linux-x64`, so do not install with
`--omit=optional`. Tests run on the Node.js that started `mutate-net`.

## Archives

`mutate-net-<version>-<platform>.zip` (Windows) or `.tar.gz` (`linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`): extract
it anywhere and run `mutate` in it. Archives have every part; to turn one
off, delete the file with its [name](#choosing-the-parts) in the `components` folder. `SHA256SUMS` lists the checksums.

On macOS, an archive downloaded with a browser is quarantined and Gatekeeper refuses to open it, because it is not
notarized. Use Homebrew, or `curl` to download it.

## Dashboard

The dashboard is a web app that runs in the background, for you, for a team or on a build server. The CLI's installers leave it out unless
you tick **Dashboard** or ask for it (`/DASHBOARD`, `ADDLOCAL=ALL`, `--with-dashboard`, `-WithDashboard`, or yes to the .deb's question).
To install it alone:

| | |
| --- | --- |
| Windows | `winget install RafsanulHasan.MutateNet.Dashboard`, or `mutate-dashboard-<version>-win-x64-setup.exe`, which asks whom to install for. The `.msi` installs it for you only |
| Linux, macOS | `curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.sh \| sh -s -- --dashboard`. Installs in `~/.local/lib/mutate-dashboard`, runs in the background as you, and prints the upload key once |
| Debian, Ubuntu | `sudo apt install mutate-dashboard`. Registers a systemd service and prints the upload key once. Without the repository: `sudo apt install ./mutate-dashboard_1.0.0-preview8_amd64.deb` |
| Any system | `install-dashboard.ps1`, with PowerShell |
| macOS | `mutate-dashboard-<version>-osx-arm64.pkg` or `-osx-x64.pkg`, with the limitation [above](#macos-package) |
| macOS, Homebrew | `brew install rafsanulhasan/mutate/mutate-dashboard`, then `brew services start mutate-dashboard`. It runs as you and refuses uploads until you give it a key (see [Configuration](dashboard.md#configuration)). For one with a key of its own, run `mutate-dashboard service install --user` instead, or with `sudo` and without `--user` a daemon for the whole machine |

The Windows installer has two ways, and the first needs no administrator:

| | Only for me (default) | For everyone |
| --- | --- | --- |
| Switch | `/CURRENTUSER`; winget: `--scope user` | `/ALLUSERS`; winget: `--scope machine` |
| Administrator | Not needed | Windows asks for one |
| Runs | While you are signed in | As a Windows service, from the start of the computer |
| Program | `%LocalAppData%\Programs\mutate-dashboard` | `%ProgramFiles%\mutate-dashboard` |
| Reports and settings | `%LocalAppData%\mutate-dashboard` | `%ProgramData%\mutate-dashboard` |

`first-install.txt` in the reports folder holds the upload key of the first install; for everyone, only administrators can
read it. Store the key and delete the file. `/S` installs silently. Both ways use port 5080, so remove one before you
install the other.

Removing the package keeps the reports; `sudo apt purge mutate-dashboard` deletes them. Settings, the container image and
the service commands are in [dashboard.md](dashboard.md).

## What was tested

For preview9 each of these was installed fresh, used, upgraded from preview8 and removed (2026-12-31):

- **Windows**, in Windows Sandbox: the .exe, the .msi and the PowerShell script of mutate.net and of the dashboard, the dashboard's .exe both for one user and as a service.
- **Linux**: the .deb packages, `install.sh`, the .NET tool and the dashboard, with `build/installers/shared/test-upgrade.sh`.
- **macOS**: nothing, there was no Mac.

Removing leaves what the programs made themselves: mutate.net's cache (`mutate.net` in the local data folder), and the dashboard's database, keys, settings and log, so that a new
installation goes on where the old one ended. On Windows the .msi takes about two minutes to install, the .exe 10 to 17 s.

## Building the packages

```shell
build/pack.sh            # the .NET tool, and the native engines for every platform
build/installers/build.sh      # everything else, in artifacts/installers
build/installers/build.sh artifacts/installers linux-x64     # one platform
```

`build/installers/shared/test-upgrade.sh <files of a release> <new files>` installs the release, upgrades it and removes it again with the install script, the `.deb` and the
.NET tool, mutates the C# Calculator with each version, and checks that chosen parts and the dashboard's reports are kept and that no file is left behind. From preview 8 to the
code of preview 9 all of them work on Linux x64.

The build scripts run on Linux and cross-build for every platform; they list what they need, and
[build/installers](../build/installers) has everything that makes the installers. How each package gets to its
registry is in [publishing-installers.md](publishing-installers.md).
