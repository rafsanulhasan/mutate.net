# Installation guide

How to install mutate.net 1.0.0-preview8 and its dashboard from the files of the
[GitHub release](https://github.com/rafsanulhasan/mutate.net/releases/tag/v1.0.0-preview8), step by step. The exact commands, with
every argument, are in [commands.md](commands.md).

- **mutate.net** is the command line tool, `mutate`. Its installers let you leave out languages, test runners, test
  frameworks and reporters, and can install the dashboard too (off unless you ask for it).
- **The dashboard**, `mutate-dashboard`, is a web page at <http://localhost:5080> that keeps and compares your reports. It is
  optional and has installers of its own.

None of these files needs .NET to run mutate.net. Mutating a project needs that project's own tools: the .NET SDK for C# and F#,
Node.js 22.12 or later for JavaScript and TypeScript, Python 3.10 or later with pytest, Go 1.24 or later, cargo for Rust,
a JDK 11 or later with Maven or Gradle for Java, CMake 3.15 or later with a compiler for C and C++, PHP 8.1 or later with PHPUnit for PHP.
Java, C, C++ and PHP are new in preview8.
.NET developers can also use the NuGet package: `dotnet tool install --global dotnet-mutate --prerelease`.

## Which file do I need?

| System | mutate.net | Dashboard only | Administrator |
| --- | --- | --- | --- |
| Windows 10 and 11, x64 (Arm through emulation) | `mutate-net-1.0.0-preview8-win-x64-setup.exe` | `mutate-dashboard-1.0.0-preview8-win-x64-setup.exe` | Not needed |
| Windows, when an antivirus blocks the .exe, or for deployment tools | `mutate-net-1.0.0-preview8-win-x64.msi` | `mutate-dashboard-1.0.0-preview8-win-x64.msi` | Not needed |
| Debian, Ubuntu | `mutate-net-standalone_1.0.0-preview8_amd64.deb` (`arm64` on Arm) | `mutate-dashboard_1.0.0-preview8_amd64.deb` (`arm64`) | `sudo` |
| Any Linux with glibc | `install.sh` | `install.sh --dashboard` | Not needed |
| macOS 15 or later | `mutate-net-1.0.0-preview8-osx-arm64.pkg` (Apple silicon) or `-osx-x64.pkg` (Intel) | `mutate-dashboard-1.0.0-preview8-osx-arm64.pkg` or `-osx-x64.pkg` | Not needed |
| Any of them, from PowerShell | `install.ps1` | `install-dashboard.ps1` | Not needed |
| Anything else, CI images | The `.zip` (Windows) or `.tar.gz` archive: extract it and run `mutate` in it | The same for `mutate-dashboard` | Not needed |

`SHA256SUMS` has the checksum of every file. Alpine and other Linuxes with musl need the NuGet package.

## Known limitations

- **The macOS .pkg files have never run on a Mac.** Their structure is checked, nothing more. No other macOS program of
  mutate.net has run on a real Mac either.
- **The macOS .pkg files are not signed or notarized by Apple.** macOS blocks them until you allow them, see
  [below](#macos).
- **The Windows installers are not code-signed.** SmartScreen can warn ("Windows protected your PC"): choose **More info**,
  then **Run anyway**.
- **The Linux Arm programs have not run on real Arm hardware.**

## Windows

### With the .exe installer

1. Open `mutate-net-1.0.0-preview8-win-x64-setup.exe`. Windows does not ask for an administrator.
2. Accept the license, then tick what you want in the tree. Everything is ticked but **Dashboard**. The C# support alone
   is about 50 MB; leaving out a test runner or a reporter saves next to nothing.
3. Pick a folder, or keep `%LocalAppData%\Programs\mutate.net`.
4. Open a **new** terminal, go to a test project and run `mutate`.

With **Dashboard** ticked, the page is at <http://localhost:5080> from then on, whenever you are signed in. The key that uploads
need is in `%LocalAppData%\mutate-dashboard\first-install.txt`: store it somewhere safe and delete the file.

### The dashboard only, for you or as a Windows service

Open `mutate-dashboard-1.0.0-preview8-win-x64-setup.exe` and choose:

| | Only for me (default) | For everyone |
| --- | --- | --- |
| Administrator | Not needed, no UAC prompt | Windows asks for one |
| Runs | While you are signed in | As a Windows service, from the start of the computer |
| Program | `%LocalAppData%\Programs\mutate-dashboard` | `%ProgramFiles%\mutate-dashboard` |
| Reports, settings and `first-install.txt` | `%LocalAppData%\mutate-dashboard` | `%ProgramData%\mutate-dashboard` |

Both use port 5080, so remove one before you install the other.

### With the .msi

Open `mutate-net-1.0.0-preview8-win-x64.msi`. It has the same tree of parts, also for you only and without an administrator, always in
`%LocalAppData%\Programs\mutate.net`. The .msi of the dashboard installs it for you only; the Windows service needs the .exe.

The .exe and the .msi do not mix: each refuses to run while the other's install is there. Remove that one first.

## Linux

### Debian and Ubuntu, with the .deb

```shell
sudo apt install ./mutate-net-standalone_1.0.0-preview8_amd64.deb
```

It asks whether to run the dashboard on this computer; the answer is no unless you say yes. With yes it runs as a systemd
service, and its upload key is in `/etc/mutate-dashboard/first-install.txt`, which only root can read. To change your mind:
`sudo dpkg-reconfigure mutate-net-standalone`. This package always has every language, runner and reporter.

### Any Linux, without root

```shell
sh install.sh                    # or: curl -fsSL <address of the release>/install.sh | sh
sh install.sh --with-dashboard   # with the dashboard
```

The script downloads the archives of its release, checks them, and installs in `~/.local`. If `~/.local/bin` is not on your
PATH, it adds it in your shell's start-up file; open a new terminal afterwards. The dashboard runs under your own systemd while you are
signed in, and the script prints its upload key once.

## macOS

1. Open the `.pkg` for your Mac. macOS says that it cannot check it, because it is not signed: close the message, go to
   **System Settings > Privacy & Security**, and choose **Open Anyway** next to its name.
2. Click through the installer. On **Installation Type** choose the parts; everything is ticked but **Dashboard**. It
   installs for you only, in `~/.local`, and needs no administrator.
3. Open a new Terminal window, go to a test project and run `mutate`.

The dashboard's upload key is in `~/Library/Application Support/mutate-dashboard/first-install.txt`.

If the package does not work, `install.sh` does the same without it, and files that `curl` downloads are not blocked:

```shell
curl -fsSL https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.sh | sh
```

## Any system, with PowerShell

```powershell
irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install.ps1 | iex             # mutate.net
irm https://github.com/rafsanulhasan/mutate.net/releases/download/v1.0.0-preview8/install-dashboard.ps1 | iex   # the dashboard
```

They work in Windows PowerShell 5.1 and in PowerShell 7 on Windows, Linux and macOS. On Windows they download the .exe installer,
check it and run it silently; elsewhere they do the same with `install.sh`.

## Check it

```shell
mutate --version                  # 1.0.0-preview8
mutate                            # in the folder of a test project
mutate-dashboard service status --user   # the dashboard, when it runs for you
```

`mutate: command not found`, or "not recognized", right after installing means that the terminal is older than the
install: open a new one.

## Upgrade, change or remove

- **Upgrade:** install the newer version over the old one, the same way as before. It keeps the parts you chose, the dashboard,
  its reports and its settings.
- **Add or remove parts:** run the installer again and change the ticks. For the .msi: Settings > Apps > mutate.net > Modify, or
  open the file again.
- **Remove:** Settings > Apps on Windows, `sudo apt remove mutate-net-standalone` on Debian and Ubuntu,
  `sh install.sh --uninstall` on Linux and macOS (also after the .pkg). The dashboard's reports and settings stay.
  So do the compiled copies that mutate.net keeps to start faster, at most 512 MB: delete the folder `mutate.net/precompiled` in `%LOCALAPPDATA%` on Windows,
  `~/.local/share` on Linux or `~/Library/Application Support` on macOS.

The .exe and the PowerShell script install the dashboard as a program of its own, so remove it separately. The commands for all of this are in
[commands.md](commands.md).
