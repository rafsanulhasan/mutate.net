# Installer commands

Every way to run the installers of mutate.net 1.0.0-preview7 from a command line, for scripts and for machines you manage.
Which file is for whom is in [installation_guide.md](installation_guide.md).

The examples use these names; run them in the folder that has the files:

| Here | File |
| --- | --- |
| `setup.exe` | `mutate-net-1.0.0-preview7-win-x64-setup.exe` |
| `mutate.msi` | `mutate-net-1.0.0-preview7-win-x64.msi` |
| `dashboard-setup.exe` | `mutate-dashboard-1.0.0-preview7-win-x64-setup.exe` |
| `dashboard.msi` | `mutate-dashboard-1.0.0-preview7-win-x64.msi` |
| `mutate.deb` | `mutate-net-standalone_1.0.0-preview7_amd64.deb` (or `_arm64`) |
| `dashboard.deb` | `mutate-dashboard_1.0.0-preview7_amd64.deb` (or `_arm64`) |
| `mutate.pkg` | `mutate-net-1.0.0-preview7-osx-arm64.pkg` (or `-osx-x64`) |
| `dashboard.pkg` | `mutate-dashboard-1.0.0-preview7-osx-arm64.pkg` (or `-osx-x64`) |

## At a glance

| To | Windows .exe | Windows .msi | .deb | `install.sh` | `install.ps1` |
| --- | --- | --- | --- | --- | --- |
| Install everything, no questions | `setup.exe /S` | `msiexec /i mutate.msi /qn` | `sudo DEBIAN_FRONTEND=noninteractive apt install -y ./mutate.deb` | `sh install.sh` | `./install.ps1` |
| Install with the dashboard | `setup.exe /S /DASHBOARD` | `msiexec /i mutate.msi ADDLOCAL=ALL /qn` | [Answer first](#debian-and-ubuntu-deb) | `sh install.sh --with-dashboard` | `./install.ps1 -WithDashboard` |
| Only C# and JavaScript | `setup.exe /S /COMPONENTS=csharp,js` | [`ADDLOCAL=`](#choosing-features) | Not possible | `sh install.sh --components csharp,js` | `./install.ps1 -Components csharp,js` |
| Everything but Rust | `setup.exe /S /COMPONENTS=all,-rust` | `msiexec /i mutate.msi ADDLOCAL=ALL REMOVE=rust,dashboard /qn` | Not possible | `sh install.sh --components all,-rust` | `./install.ps1 -Components 'all,-rust'` |
| Leave the PATH alone | `/NOPATH` | `REMOVE=path` | `/usr/bin` is on it | `--no-path` | `-NoPath` |
| Another folder | `/D=C:\Tools\mutate` | Not possible | Not possible | `--prefix <folder>` | Not possible |
| Only the dashboard | `dashboard-setup.exe /S` | `msiexec /i dashboard.msi /qn` | `sudo apt install ./dashboard.deb` | `sh install.sh --dashboard` | `./install-dashboard.ps1` |
| Remove mutate.net | `uninstall.exe /S` | `msiexec /x mutate.msi /qn` | `sudo apt remove mutate-net-standalone` | `sh install.sh --uninstall` | `./install.ps1 -Uninstall` |

## The names of the parts

`/COMPONENTS`, `--components`, `--add`, `--remove` and `-Components` take these names, separated by commas and without spaces. The .msi takes
the same names with `_` instead of `-`, in `ADDLOCAL` and `REMOVE`.

| Group | Names |
| --- | --- |
| Languages | `csharp`, `fsharp` (brings C#), `js`, `python`, `go`, `rust`, `java`, `cpp` (C, C++ and assembly), `php`, `wasm` (compiled WebAssembly), `native` (machine code, Linux and macOS on x64 and Arm64, Windows on x64), `llvm` (LLVM IR, Linux and macOS) |
| .NET test runners | `dotnet-runner-mtp`, `dotnet-runner-vstest` |
| .NET test frameworks | `dotnet-framework-xunit`, `-nunit`, `-mstest`, `-tunit`, `-bunit`, `-property` (FsCheck, CsCheck), `-architecture` (NetArchTest, ArchUnitNET), each after `dotnet-framework` |
| JavaScript test runners | `js-runner-vitest`, `js-runner-jest`, `js-runner-karma`, `js-runner-tap`, `js-runner-command` |
| JavaScript test frameworks | `js-framework-mocha`, `js-framework-jasmine`, `js-framework-cucumber` |
| Reporters | `reporter-html`, `reporter-markdown`, `reporter-pdf`, `reporter-stryker`, `reporter-toon`, `reporter-github`, `reporter-dashboard` (JSON is always there) |
| Other tools | `tool-suggest-tests`, `tool-ts-checker` |
| Everything | `all` |

`java`, `cpp`, `php`, `wasm`, `native` and `llvm` come with preview8. The files of 1.0.0-preview7 do not know these names and stop with an error.

The rules for a list, everywhere but in the .msi:

- A group that you name nothing of is installed whole: `js` is JavaScript with every runner, framework, reporter and tool, and no
  other language.
- Naming a runner or a framework brings its language: `js-runner-vitest,reporter-html` is JavaScript with Vitest only, with the
  HTML and JSON reports.
- A minus leaves one part out: `all,-rust,-tool-suggest-tests`.
- Without a list an upgrade keeps the parts you have, and a first install takes them all.
- A name that does not exist stops the install with exit code 2, and nothing changes.

## Windows: .exe

```text
setup.exe [/S] [/COMPONENTS=<names>] [/DASHBOARD] [/NOPATH] [/D=<folder>]
```

| Argument | Meaning |
| --- | --- |
| `/S` | Silent: no window, no questions |
| `/COMPONENTS=<names>` | Only these parts |
| `/DASHBOARD` | Install the dashboard too, for you only. An upgrade updates it without being told |
| `/NOPATH` | Do not add mutate.net to your PATH |
| `/D=<folder>` | Another folder. It must be the last argument, and without quotes even with spaces |

```powershell
.\setup.exe /S /COMPONENTS=csharp,dotnet-framework-xunit,reporter-html
.\setup.exe /S /COMPONENTS=all,-rust /DASHBOARD /D=C:\Tools\mutate net
```

A console does not wait for a silent installer. To wait and see the exit code (0: installed; 1: refused, for example because the .msi
is installed, or cancelled; 2: a wrong part name, or it failed):

```powershell
$setup = Start-Process .\setup.exe '/S', '/COMPONENTS=csharp,js' -Wait -PassThru
$setup.ExitCode
```

Remove it:

```powershell
& "$env:LOCALAPPDATA\Programs\mutate.net\uninstall.exe" /S          # mutate.net
& "$env:LOCALAPPDATA\Programs\mutate-dashboard\uninstall.exe" /S    # the dashboard; reports and settings stay
```

### The dashboard

```text
dashboard-setup.exe [/S] [/CURRENTUSER | /ALLUSERS] [/NOPATH] [/D=<folder>]
```

| Argument | Meaning |
| --- | --- |
| `/CURRENTUSER` | For you only, started when you sign in. No administrator, no UAC prompt. The default |
| `/ALLUSERS` | For everyone, as a Windows service. Needs an administrator: run it from an elevated prompt, or Windows asks |
| `/S`, `/NOPATH`, `/D=` | As above |

```powershell
.\dashboard-setup.exe /S                                                   # in user space
Start-Process .\dashboard-setup.exe '/S', '/ALLUSERS' -Verb RunAs -Wait    # as a Windows service
& "$env:ProgramFiles\mutate-dashboard\uninstall.exe" /S                    # remove the service, as an administrator
```

## Windows: .msi

```powershell
msiexec /i mutate.msi                 # with windows
msiexec /i mutate.msi /qb             # only a progress bar
msiexec /i mutate.msi /qn             # silent
msiexec /i mutate.msi /qn /l*v log.txt   # silent, with a log to find out why it failed
msiexec /x mutate.msi /qn             # remove, with the dashboard if this .msi installed it
```

It installs for the current user, always in `%LocalAppData%\Programs\mutate.net`, so run it as that user and not as an administrator. In PowerShell,
`Start-Process msiexec '/i mutate.msi /qn' -Wait` waits for it. Exit code 0 is done; 1603 is refused or failed, and the log has the reason.

### Choosing features

`ADDLOCAL` installs exactly what it names, plus the groups above it. So unlike `/COMPONENTS` it needs `core` (the program), and
every runner, framework and reporter that you want. The names are those [above](#the-names-of-the-parts) with `_`, and `core`,
`path` (add to PATH) and `dashboard`.

```powershell
# Everything but the dashboard: the default
msiexec /i mutate.msi /qn
# Everything, with the dashboard
msiexec /i mutate.msi ADDLOCAL=ALL /qn
# Everything but Rust and the dashboard
msiexec /i mutate.msi ADDLOCAL=ALL REMOVE=rust,dashboard /qn
# C# with xUnit on Microsoft.Testing.Platform, and the HTML report
msiexec /i mutate.msi ADDLOCAL=core,path,csharp,dotnet_runner_mtp,dotnet_framework_xunit,reporter_html /qn
# JavaScript with Vitest, and the dashboard
msiexec /i mutate.msi ADDLOCAL=core,path,js,js_runner_vitest,reporter_html,reporter_dashboard,dashboard /qn

# Later: add the dashboard, or remove Go, and keep the rest
msiexec /i mutate.msi ADDLOCAL=dashboard /qn
msiexec /i mutate.msi REMOVE=go /qn
```

The dashboard has one feature, so there is nothing to choose:

```powershell
msiexec /i dashboard.msi /qn
msiexec /x dashboard.msi /qn          # reports and settings stay
```

## Debian and Ubuntu: .deb

```shell
sudo apt install ./mutate.deb                                          # asks about the dashboard
sudo DEBIAN_FRONTEND=noninteractive apt install -y ./mutate.deb        # no question, no dashboard

# No question, with the dashboard: answer it first
echo "mutate-net-standalone mutate-net-standalone/dashboard boolean true" | sudo debconf-set-selections
sudo DEBIAN_FRONTEND=noninteractive apt install -y ./mutate.deb

sudo dpkg-reconfigure mutate-net-standalone                            # add or remove the dashboard later
sudo apt remove mutate-net-standalone                                  # remove; the dashboard's reports and settings stay
sudo apt purge mutate-net-standalone                                   # remove them too

sudo apt install ./dashboard.deb                                       # only the dashboard, as a systemd service
sudo apt remove mutate-dashboard                                       # or purge, to delete its reports and settings
```

`apt` needs the `./` in front of a file. It also installs git, which `--since` uses; `--no-install-recommends` leaves that out.

## Linux and macOS: install.sh

```shell
sh install.sh [options]
curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview7/install.sh | sh -s -- [options]
```

| Option | Meaning |
| --- | --- |
| `--components <names>` | Only these parts |
| `--add <names>`, `--remove <names>` | Change the parts you have |
| `--list` | Show the names of the parts |
| `--with-dashboard` | Install the dashboard too. With `--uninstall`, remove both |
| `--dashboard` | Only the dashboard, to install or with `--uninstall` to remove |
| `--prefix <folder>` | Another folder than `~/.local`. Use the same one to upgrade or uninstall |
| `--no-path` | Leave your shell's start-up file alone |
| `--from <folder or URL>` | Take the archives and `SHA256SUMS` from there |
| `--uninstall` | Remove mutate.net |

```shell
sh install.sh --components csharp,js --with-dashboard
sh install.sh --add python                           # keep the rest
sh install.sh --remove reporter-pdf,rust
sh install.sh --uninstall --with-dashboard           # both; reports and settings stay
```

The dashboard then runs while you are signed in. On Linux, `loginctl enable-linger` keeps it running from the start of the machine.

## macOS: .pkg

These commands follow Apple's documentation. They have not run on a Mac.

```shell
xattr -d com.apple.quarantine mutate.pkg                              # only if a browser downloaded it: allow it to open
installer -pkg mutate.pkg -target CurrentUserHomeDirectory            # everything but the dashboard
installer -pkg dashboard.pkg -target CurrentUserHomeDirectory         # the dashboard

# Choose the parts: write the choices to a file, set attributeSetting to 1 or 0 for "selected", and install with it
installer -pkg mutate.pkg -target CurrentUserHomeDirectory -showChoiceChangesXML > choices.xml
installer -pkg mutate.pkg -target CurrentUserHomeDirectory -applyChoiceChangesXML choices.xml

sh install.sh --uninstall --with-dashboard                            # remove both: the package installs to the same place
```

## Any system: install.ps1 and install-dashboard.ps1

```text
install.ps1 [-Components <names>] [-WithDashboard] [-NoPath] [-From <folder or URL>] [-Uninstall]
install-dashboard.ps1 [-NoPath] [-From <folder or URL>] [-Uninstall]
```

| Parameter | Meaning |
| --- | --- |
| `-Components <names>` | Only these parts. Quote a list with a minus in it: `'all,-rust'` |
| `-WithDashboard` | Install the dashboard too. With `-Uninstall`, remove both |
| `-NoPath` | Leave your PATH alone |
| `-From <folder or URL>` | Take the files of the release from there |
| `-Uninstall` | Remove it. The dashboard's reports and settings stay |

```powershell
$release = 'https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview7'
irm $release/install.ps1 | iex                                                                          # without parameters
& ([scriptblock]::Create((irm $release/install.ps1))) -Components csharp,js -WithDashboard              # with parameters

./install.ps1 -Components 'all,-rust' -NoPath                                                           # a downloaded script
powershell -ExecutionPolicy Bypass -File install.ps1 -WithDashboard                                     # when Windows blocks scripts
./install.ps1 -Uninstall -WithDashboard
```

On Windows the scripts use the .exe installer and always its default folder; use `dashboard-setup.exe /ALLUSERS` for the Windows service.

## Without internet access

Copy the files to the machine, or to a web server that it can reach:

```shell
sh install.sh --from /media/usb/mutate.net                      # needs the .tar.gz of its platform and SHA256SUMS
sh install.sh --from https://files.example.com/mutate.net
```

```powershell
./install.ps1 -From D:\mutate.net                               # needs the -setup.exe and SHA256SUMS
```

The .exe, .msi, .deb and .pkg files have everything in them and download nothing. `apt` can still want packages that the .deb depends on.

## Checksums

```shell
sha256sum --check --ignore-missing SHA256SUMS                   # Linux
shasum -a 256 --check --ignore-missing SHA256SUMS               # macOS
```

```powershell
(Get-FileHash .\mutate-net-1.0.0-preview7-win-x64-setup.exe).Hash   # Windows: compare with the line in SHA256SUMS
```

## The dashboard's service

The installers do this for you; run it to change the address or when the dashboard does not start. With `--user` it is about the
dashboard of your own account; without it, about the one for the whole machine, which needs an administrator or `sudo`.

```shell
mutate-dashboard service status --user
mutate-dashboard service stop --user
mutate-dashboard service start --user
mutate-dashboard service install --user --urls http://localhost:6000    # another address
mutate-dashboard service install --key-file key.txt                     # write the first upload key to a file, not to the screen
```

More on settings, keys and uploads: [docs/dashboard.md](https://github.com/rafsanulhasan/mutate.net/blob/main/docs/dashboard.md).
