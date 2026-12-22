# Installing mutate.net

Pick the row that fits. They all have the same program and the same options; they differ in what must already be on
the machine and in which languages you can leave out.

| Install | For | Needs .NET | Command | Languages |
| --- | --- | --- | --- | --- |
| [.NET tool](#net-tool) | .NET developers, any OS | The .NET 10 or 11 runtime | `dotnet mutate` | All |
| [Windows installer](#windows), winget | Windows x64, and Arm through emulation | No | `mutate` | Your choice |
| [apt](#debian-and-ubuntu) | Debian and Ubuntu, x64 and arm64 | No | `mutate` | Your choice |
| [Homebrew](#macos-and-homebrew) | macOS 15+ on Apple silicon and Intel, and Linux | No | `mutate` | Your choice |
| [npm](#npm) | JavaScript and TypeScript projects | No | `npx mutate-net` | JavaScript/TypeScript |
| [Archive](#archives) | Anything else, CI images | No | `mutate` | All |

> **Status:** the .NET tool is on NuGet. The other packages are built and tested from this repository but not
> published yet, so the winget, apt, Homebrew and npm commands below do not work until they are. To build them
> yourself, see [Building the packages](#building-the-packages).

"Needs .NET: no" is about running mutate.net itself. Mutating a project needs that project's own tools: the .NET SDK for
C# and F#, Node.js 20+ for JavaScript/TypeScript, cargo for Rust, Go 1.24+ for Go, Python 3.10+ with pytest for Python.

The [dashboard](dashboard.md) is a separate package, `mutate-dashboard`: see [Dashboard](#dashboard).

## Choosing languages

The Windows installer, apt and Homebrew split mutate.net into a core and one component per language:

| Component | Adds | Installed size (Linux x64) |
| --- | --- | ---: |
| core | The `mutate` command, reports, the .NET runtime it runs on | 102 MB |
| `csharp` | C# (Roslyn) | 47 MB |
| `fsharp` | F# (FSharp.Compiler.Service); brings `csharp` with it | 48 MB |
| `js` | JavaScript and TypeScript | 4 MB |
| `rust` | Rust | 3 MB |
| `go` | Go | 6 MB |
| `python` | Python | 3 MB |

There is no component per test runner. A runner's support is a few kilobytes and comes with its language, and mutate.net
finds the runner the project uses (Vitest or Jest, Microsoft.Testing.Platform or VSTest).

Running mutate.net on a project whose language was left out says so, with the command that adds it:

```text
This install of mutate.net has no F# support (component 'fsharp'). Add it: sudo apt install mutate-net-fsharp
```

## .NET tool

```shell
dotnet tool install --global dotnet-mutate --prerelease
dotnet mutate
```

Per repository: `dotnet new tool-manifest`, then `dotnet tool install dotnet-mutate --prerelease`. This package always has
every language.

## Windows

```powershell
winget install RafsanulHasan.MutateNet
winget install RafsanulHasan.MutateNet --custom "/COMPONENTS=csharp,js"   # only these languages
```

Or run `mutate-net-<version>-win-x64-setup.exe` and tick the languages. It installs for the current user, in
`%LocalAppData%\Programs\mutate.net`, so it needs no administrator, and adds that folder to your PATH: open a new
terminal afterwards. Unattended:

| Switch | Meaning |
| --- | --- |
| `/S` | Silent |
| `/COMPONENTS=csharp,js` | Only these languages; `/COMPONENTS=all` for every one. Without it an upgrade keeps the ones you have, and a first install takes them all |
| `/NOPATH` | Leave the PATH alone |
| `/D=C:\Tools\mutate` | Another folder. Must come last, without quotes |

To add or remove a language later, run the installer again. Uninstall from Settings > Apps, or with
`winget uninstall RafsanulHasan.MutateNet`; only files the installer put there are deleted.

The installer is not code-signed yet, so Windows SmartScreen can warn when you download and open it by hand.

## Debian and Ubuntu

```shell
sudo install -d /etc/apt/keyrings
curl -fsSL https://rafsanulhasan.github.io/mutate-apt/mutate-net.gpg | sudo tee /etc/apt/keyrings/mutate-net.gpg > /dev/null
echo "deb [signed-by=/etc/apt/keyrings/mutate-net.gpg] https://rafsanulhasan.github.io/mutate-apt stable main" |
  sudo tee /etc/apt/sources.list.d/mutate-net.list
sudo apt update

sudo apt install mutate-net                          # every language
sudo apt install mutate-net-csharp mutate-net-js     # or only some
```

Packages: `mutate-net` (all of them), `mutate-net-core`, and `mutate-net-` followed by `csharp`, `fsharp`, `js`, `rust`,
`go` or `python`. They need glibc 2.27 or later. Without the repository, download the `.deb` files and run
`sudo apt install ./mutate-net-core_*.deb ./mutate-net-js_*.deb`.

## macOS and Homebrew

```shell
brew install rafsanulhasan/mutate/mutate-net
brew install rafsanulhasan/mutate/mutate-net --without-fsharp --without-rust   # leave languages out
```

The full name makes Homebrew 6 trust this one formula; `brew trust` has more on that. The options are `--without-` followed by
`csharp`, `fsharp`, `js`, `rust`, `go` or `python`. The formula works on Linux too.

No Mac was available to run the macOS build on. The formula is tested with Homebrew on Linux.

## npm

```shell
npm install --save-dev mutate-net
npx mutate-net
```

For JavaScript and TypeScript only, on Windows, macOS and Linux with glibc (not Alpine). npm downloads the program for your platform as a
second package, such as `@mutate-net/linux-x64`, so do not install with `--omit=optional`. Tests run on the Node.js
that started `mutate-net`.

## Archives

`mutate-net-<version>-<platform>.zip` (Windows) or `.tar.gz` (`linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`): extract
it anywhere and run `mutate` in it. Archives have every language. `SHA256SUMS` lists the checksums.

On macOS, an archive downloaded with a browser is quarantined and Gatekeeper refuses to open it, because it is not
notarized. Use Homebrew, or `curl` to download it.

## Dashboard

The dashboard is a web app that runs in the background, for a team or on a build server. It is never installed with the CLI:

| | |
| --- | --- |
| Windows | `winget install RafsanulHasan.MutateNet.Dashboard`, or `mutate-dashboard-<version>-win-x64-setup.exe`. Needs an administrator: it installs in Program Files and registers a Windows service. The upload key of the first install is in `%ProgramData%\mutate-dashboard\first-install.txt`, which only administrators can read; delete the file once you have stored the key |
| Debian, Ubuntu | `sudo apt install mutate-dashboard`. Registers a systemd service and prints the upload key once |
| macOS | `brew install rafsanulhasan/mutate/mutate-dashboard`, then `brew services start mutate-dashboard`. It runs as you and refuses uploads until you give it a key (see [Configuration](dashboard.md#configuration)). For a daemon with a key of its own, run `sudo mutate-dashboard service install` instead |

Removing the package keeps the reports; `sudo apt purge mutate-dashboard` deletes them. Settings, the container image and
the service commands are in [dashboard.md](dashboard.md).

## Building the packages

```shell
build/pack.sh            # the .NET tool, and the native engines for every platform
build/installers.sh      # everything else, in artifacts/installers
build/installers.sh artifacts/installers linux-x64     # one platform
```

They run on Linux and cross-build for every platform; the scripts list what they need. How each package gets to its
registry is in [publishing-installers.md](publishing-installers.md).
