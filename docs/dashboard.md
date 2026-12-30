# The mutate.net dashboard

The dashboard keeps the reports of your mutation runs in one place: every upload is stored, so you can see a
branch's score over time, open any version's latest report in the browser, and put a live mutation score badge in
a README. It plays the part of the [Stryker Dashboard](https://dashboard.stryker-mutator.io), but it is mutate.net's
own and you host it yourself: one small ASP.NET Core app with one SQLite file, no other services.

- **Source:** `src/Mutate.Dashboard` (not part of the `dotnet-mutate` package).
- **Upload:** `dotnet mutate run --reporter dashboard` (or `PUT /api/reports/...` with any HTTP client).
- **Pages:** a project list, a page per project with its branches and a score history chart (a line marks where [the score rule](loop-detection.md#moving-from-preview8)
  of preview9 starts), and a report page
  that shows the same HTML report the tool writes (`mutate-report.html`), source included, and the [code coverage](code-coverage.md).
- **Add projects:** [point it at a folder or a git repository](#add-projects), on GitHub, GitLab, Bitbucket or your own
  server, and it shows the reports it finds there. It can also [run the mutation tests itself](#run-mutation-tests-from-the-dashboard),
  which is off until you turn it on.
- **Keep it private:** with a read key set, it asks for [a sign-in](#ask-for-a-sign-in) before it shows anything.
- **Watch live:** `--dashboard-live` shows a run [while it goes on](#watch-a-run-live).

> **Update a dashboard of 1.0.0-preview7 or older before you rely on a key.** [Added projects](#add-projects), [live runs](#watch-a-run-live), the
> [sign-in](#ask-for-a-sign-in) with its `ReadKeys`, and `AdminKeys` are new in preview8. preview7 ignores those settings, so anyone who can open it can
> read it, also with a read key set.

> **Until you set a read key, anyone who can open the dashboard can read everything on it:** every report with its source code, folder paths,
> run arguments, the output of runs and live runs. [Set one](#ask-for-a-sign-in) before others can reach its address. The other keys protect uploads
> and changes only.

## Run it

| | Best for | Starts with the machine |
| --- | --- | --- |
| [Background service](#as-a-background-service) | A Windows, Linux or macOS machine without Docker | Yes; with `--user`, when you sign in |
| [Container](#as-a-container) | A server or cluster that runs containers | With `--restart unless-stopped` |
| [From source](#from-source) | Trying it out, working on it | No |

### As a background service

`mutate-dashboard` is one program that needs no .NET on the machine, and it registers itself with the system's own
service manager: a Windows service or a systemd unit named `mutate-dashboard`, or a launchd daemon named
`net.mutate.dashboard`.

`build/dashboard.sh` packs it for each platform (`artifacts/dashboard/mutate-dashboard-<version>-<rid>.zip` or
`.tar.gz`). Unpack it in a folder that only administrators can write to, then install the service, from an elevated
terminal on Windows:

```powershell
& "C:\Program Files\mutate-dashboard\mutate-dashboard.exe" service install
```

or with sudo on Linux and macOS (without either, see [for your own account](#for-your-own-account)):

```bash
sudo /opt/mutate-dashboard/mutate-dashboard service install
```

```text
mutate-dashboard is installed: http://localhost:5080
  Settings: /etc/mutate-dashboard/settings.json
  Reports:  /var/lib/mutate-dashboard/dashboard.db
  Upload key (shown only now; MUTATE_DASHBOARD_API_KEY for uploads): 9fa51642cfe2...
mutate-dashboard is started.
```

The first install makes an upload key and shows it once; the settings file keeps only its hash. The dashboard listens
on this machine only. To let others reach it, choose the address (and open the port in the firewall):

```bash
sudo mutate-dashboard service install --urls http://0.0.0.0:5080
```

| Command | What it does |
| --- | --- |
| `service install [--urls <urls>] [--no-start] [--key-file <file>]` | Registers and starts the service. Run it again after an upgrade, or to change the address: settings, keys and reports are kept. `--key-file` writes the first install's upload key to a file instead of showing it. |
| `service uninstall [--purge]` | Removes the service. `--purge` also deletes its settings and every report. |
| `service start`, `service stop` | Starts or stops it. |
| `service status` | Exit code 0: running, 3: stopped, 4: not installed. Needs no administrator rights. |

With `--user` each works on [your own account's](#for-your-own-account) dashboard and needs no administrator.

`uninstall` and `stop` succeed when there is nothing to do, and nothing ever asks a question, so installers can call
them. Without a service manager (in a container, for example) `install` and `start` exit with code 5.

| | Windows | Linux (systemd) | macOS |
| --- | --- | --- | --- |
| Settings | `%ProgramData%\mutate-dashboard\settings.json` | `/etc/mutate-dashboard/settings.json` | `/Library/Application Support/mutate-dashboard/settings.json` |
| Reports | `%ProgramData%\mutate-dashboard\data` | `/var/lib/mutate-dashboard` | `/Library/Application Support/mutate-dashboard/data` |
| Runs as | `NT SERVICE\mutate-dashboard`, its own virtual account | `mutate-dashboard`, a system user made for it | `_www` |
| Log | Event log, Application, source `mutate-dashboard` (warnings and errors) | `journalctl -u mutate-dashboard` | `/Library/Logs/mutate-dashboard/dashboard.log` |
| After a crash | Restarted | Restarted | Restarted |

The settings file takes everything under [Configuration](#configuration), plus `Urls`. After changing it, run
`service stop` and `service start`. To upgrade, stop the service, replace the program's files and run `service install`
again. On Linux the unit may write only to `/var/lib/mutate-dashboard`; to keep the reports elsewhere, add the folder to
`ReadWritePaths` with `systemctl edit mutate-dashboard`. Ports below 1024 need a reverse proxy in front on Linux and macOS.

`service start` and `service install` fail when the dashboard cannot start, for example because its port is in use; the
log has the reason. On Windows they take about 2.5 seconds, because they wait to see that the service stays up.

Tested on Windows 11 and on Ubuntu 24.04 (systemd). The launchd daemon has unit tests, but has not been run on a real
Mac yet.

### For your own account

`--user` after any `service` command does the same for you alone, without an administrator or sudo. The program can then be
in your home folder. The Windows installers (unless you choose the service for everyone), the macOS package, `install.sh` and `install.ps1` use it; the `.deb`
packages register the machine's service. See [Installing the dashboard](installation.md#dashboard).

```bash
mutate-dashboard service install --user
```

| | Windows | Linux (systemd) | macOS |
| --- | --- | --- | --- |
| Settings | `%LocalAppData%\mutate-dashboard\settings.json` | `~/.config/mutate-dashboard/settings.json` | `~/Library/Application Support/mutate-dashboard/settings.json` |
| Reports | `%LocalAppData%\mutate-dashboard\data` | `~/.local/share/mutate-dashboard` | `~/Library/Application Support/mutate-dashboard/data` |
| Started by | The `Run` key of your registry, when you sign in | Your own systemd (`systemctl --user`) | A launchd agent, when you sign in |
| Runs | Until you sign out | Until you sign out of your last session | Until you sign out |
| Log | `%LocalAppData%\mutate-dashboard\dashboard.log`, of the last start | `journalctl --user -u mutate-dashboard` | `~/Library/Logs/mutate-dashboard/dashboard.log` |
| After a crash | Starts at the next sign-in | Restarted | Restarted |

On Linux, `loginctl enable-linger` starts it with the machine and keeps it running after you sign out; most systems allow
that without root. On Windows, `mutate-dashboardw.exe` is the program that runs in the background: the same dashboard without
a console window.

The machine's service and yours can both be installed, but only one can use port 5080: give the other an address with
`--urls`. The Linux one is tested on Ubuntu 24.04, the Windows one under Wine only, and the macOS one has unit tests only.

### As a container

The image is on Docker Hub as [`rafsanulhasan/mutate-dashboard`](https://hub.docker.com/r/rafsanulhasan/mutate-dashboard),
for linux/amd64 and linux/arm64. The tag `preview` follows the newest preview; name a version, such as
`1.0.0-preview8`, to stay on it.

```bash
docker run -d --name mutate-dashboard --restart unless-stopped -p 8080:8080 \
  -v mutate-dashboard:/data \
  -e Dashboard__ApiKeys=<key> \
  rafsanulhasan/mutate-dashboard:preview
```

or with Compose:

```yaml
services:
  dashboard:
    image: rafsanulhasan/mutate-dashboard:preview
    restart: unless-stopped
    ports: ["8080:8080"]
    environment:
      Dashboard__ApiKeys: ${MUTATE_DASHBOARD_API_KEY:?set a key}
    volumes: ["reports:/data"]
    read_only: true
    tmpfs: [/tmp]
    cap_drop: [ALL]
volumes:
  reports:
```

The image listens on port 8080, keeps the database in the `/data` volume (`/data/dashboard.db`) and has a health check
(`GET /health`). It is built on .NET's chiseled Ubuntu image: it runs as a non-root user (1654), has no shell or
package manager, and works with a read-only file system and no capabilities. A folder mounted on `/data` instead of a
volume must be writable by user 1654. Back up the volume to back up every report.

It has `git`, so projects can be added by their HTTPS address; for a folder, mount it (`-v /srv/bank:/projects/bank:ro`) and
add `/projects/bank`. It has neither SSH nor a .NET SDK, so it cannot clone over SSH or run mutation tests: for those use the
service, or build an image of your own with the SDK, your languages and `dotnet-mutate` in it.

To build it yourself, from the repository root (it needs more than the dashboard's own folder):

```bash
docker build -f src/Mutate.Dashboard/Dockerfile -t mutate-dashboard .
```

For linux/amd64 and linux/arm64 in one image: `docker buildx build --platform linux/amd64,linux/arm64 ...`; it needs no
emulation. The [Dashboard workflow](../.github/workflows/dashboard-image.yml) does that and pushes to Docker Hub once
the repository has a Docker Hub account and token configured.

### From source

Needs the .NET 11 SDK (the repository's `global.json`).

```bash
export Dashboard__ApiKeys="$(openssl rand -hex 24)"   # keep it: CI needs it to upload
dotnet run --project src/Mutate.Dashboard -c Release --urls http://0.0.0.0:5000
```

Reports go to `src/Mutate.Dashboard/data/dashboard.db` unless `Dashboard__Database` points elsewhere.

### Behind a reverse proxy

Behind a reverse proxy that terminates TLS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so the links the
dashboard writes (the upload answer, the badge snippet) use the public `https://` address, and browsers send the sign-in cookie over HTTPS only.

The pages are Blazor components in the "auto" render mode: a first visit works over a connection to the server, and once the
browser has downloaded them they run in it, as WebAssembly. Let WebSockets through for `/_blazor` and `/hubs/live`; without them both
fall back to plain HTTP requests, which need to reach the same instance and must not be buffered.

## Configuration

Settings live in the `Dashboard` section of `appsettings.json`, in a file named with `--settings <file>` (which wins over
`appsettings.json`; the service's `settings.json` is one), or in environment variables named `Dashboard__<Setting>` (two
underscores for each level), which win over both.

| Setting | Default | What it does |
| --- | --- | --- |
| `Database` | `data/dashboard.db` | The SQLite file. A relative path is relative to the content root: the current folder, the program's folder with `--settings`, or the project folder under `dotnet run`. |
| `ApiKeys` | none | Keys that may upload for any project. An array, or one comma-separated value (`Dashboard__ApiKeys=key1,key2`). |
| `ProjectApiKeys` | none | Keys that may upload for one project only: `[{ "Project": "github.com/owner/repo", "Key": "..." }]` (`Dashboard__ProjectApiKeys__0__Project`, `Dashboard__ProjectApiKeys__0__Key`). |
| `Thresholds:High` | `80` | A score at or above this is good: green badge and score. |
| `Thresholds:Low` | `60` | A score below this is bad: red. Between the two: orange. |
| `MaxReportBytes` | `52428800` | The largest upload accepted (50 MB). |
| `AdminKeys` | none | Keys that may add, check, run and remove projects. Without any, the `ApiKeys` may; a project's key never may. |
| `ReadKeys` | none | Keys that may only read. Once there is one, [reading needs a sign-in](#ask-for-a-sign-in). |
| `PublicBadges` | `false` | Whether badges need no key when reading does. |
| `Projects:Folders` | none | The folders that added folders must be in. Without any, every folder the dashboard can read. |
| `Projects:Data` | `projects` beside the database | Where it keeps the copies of repositories and the output of its runs. |
| `Projects:CheckMinutes` | `15` | How often it looks at added projects again. `0`: only at the start and when you ask. |
| `Projects:GitCredentials` | none | Tokens for private repositories: see [below](#private-repositories). |
| `Runs:Enabled` | `false` | Whether it may [run mutation tests itself](#run-mutation-tests-from-the-dashboard). |
| `Runs:Command` | `dotnet-mutate` or `mutate` | The mutate.net program it starts, if that is not on the `PATH`. |
| `Runs:TimeoutMinutes` | `120` | When it stops a run. |

```json
{
  "Dashboard": {
    "Database": "/var/lib/mutate-dashboard/dashboard.db",
    "ApiKeys": ["sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"],
    "ProjectApiKeys": [{ "Project": "github.com/rafsanulhasan/mutate.net", "Key": "a-key-for-this-project" }],
    "Thresholds": { "High": 85, "Low": 65 }
  }
}
```

### API keys

Uploads need a key in the `X-Api-Key` header. With no key configured the dashboard accepts no uploads at all, and says so
in its log at start-up. Reading needs a key [once you set a read key](#ask-for-a-sign-in).

Keys are never kept in memory as given: each is hashed with SHA-256 at start-up and an upload's key is hashed and
compared with every configured hash in constant time. To keep the key itself out of configuration too, configure
its hash instead, written `sha256:<64 hex digits>`:

```bash
mutate-dashboard hash-key <key>      # or: printf %s '<key>' | sha256sum
```

A global key works for every project; a project key only for its project (compared without regard to case).

### Ask for a sign-in

Set at least one read key, and the dashboard asks for a key before it shows anything:

```bash
export Dashboard__ReadKeys="$(openssl rand -hex 24)"   # or "ReadKeys": ["sha256:..."] in the settings file
```

| Key | Read | Upload and send live runs | Add, run and remove projects |
| --- | --- | --- | --- |
| `ReadKeys` | Everything | No | No |
| `ApiKeys` | Everything | Every project | Only when there are no `AdminKeys` |
| `ProjectApiKeys` | Nothing | Its project | No |
| `AdminKeys` | Everything | No | Yes |

- **In a browser,** every page first opens the sign-in page and goes on to the page you wanted after it. The browser stays signed in for up to
  14 days between visits; **Sign out** at the top ends that.
- **Programs** send the key with each request, in the `X-Api-Key` header. Without one the answer is `401`.
- **Runs of mutate.net** go on as before with their upload key.
- **Badges** need a key too, so they no longer load in a README. Set `PublicBadges` to `true` to show them to everyone: a badge
  tells the score of a project whose name and branch one knows, and nothing else.
- **Open without a key** are only `/health`, the sign-in page and the pages' own program and styles, which hold no data.

Everybody shares the keys you give out; there are no accounts. Take a key out of the settings and restart the dashboard, and everyone who signed in
with it is signed out. Signing out ends the sign-in of that browser; a page that is open in another tab can go on until it is closed or loaded
again. There is no limit on wrong tries, so use long random keys, and serve the dashboard over HTTPS when others reach it: the key and
the sign-in cookie are readable on the way otherwise. For accounts or single sign-on, put a reverse proxy that does it in front.

An empty value is no key: `Dashboard__ReadKeys=""` leaves reading open. The log says at each start when it is.

## Add projects

**Add a project** on the dashboard takes a folder on its machine or the address of a git repository, and a key (an `AdminKeys` one,
or one of the `ApiKeys` when there are none). The dashboard then looks for `mutate-report.json` files in it, now and every 15 minutes,
and shows them like uploaded ones, with their source.

| | Folder | Repository |
| --- | --- | --- |
| Give | A full path, such as `/home/me/mutate.net/samples/Bank` | What `git clone` takes: `https://`, `http://`, `ssh://` or `git@host:owner/repo.git`, of any host |
| Shown as | The folder's name, unless you give another | `host/owner/repo`, the name that uploads from CI use, so both end up on one page |
| Version | The branch that is checked out, or `local` without git | The branch or tag you give, or the default branch |
| Files | Read where they are | A copy with only the newest commit, in `Projects:Data` |

A report in the project's folder belongs to the whole project; one in a folder below it (`csharp/web/payments/.mutate/`) becomes the
module `csharp/web/payments`. `node_modules`, `bin`, `obj` and the like are skipped. Most repositories do not commit their reports: for those,
upload from CI, or let the dashboard run the tests.

The dashboard needs `git` on its `PATH` for repositories. **Whoever can read the dashboard sees
the source, the folder paths, the run arguments and the output of the last run** of every project on it.

### Private repositories

Do not put a token in the address: it is shown on the page, and refused. Give the dashboard the token in its settings:

```json
{
  "Dashboard": {
    "Projects": {
      "GitCredentials": [
        { "Url": "https://github.com/rafsanulhasan/", "Token": "<a token that can read>" },
        { "Url": "https://bitbucket.org/<workspace>/", "UserName": "x-token-auth", "Token": "<a repository access token>" }
      ]
    }
  }
}
```

A token goes only to addresses that begin with its `Url`. `UserName` is `x-token-auth` unless you give another, which GitHub accepts with any
token; use what your server documents. Over SSH, git uses the keys of the account that the dashboard runs as, and the host must
already be in its `known_hosts`.

### Run mutation tests from the dashboard

With `Runs:Enabled` set to `true`, an added project gets a **Run mutation tests** button. It runs `mutate run` in the project's folder,
shows it live, and keeps the report. One project is handled at a time. Give arguments such as `--solution Bank.slnx` when you add it.

**A run builds and executes the project's code with the dashboard's own rights.** That code can do whatever the
dashboard's account can: read its settings and database, and use its network. Turn it on only for code you trust, keep `AdminKeys`
apart from the keys that CI uses, and give the dashboard an account of its own. The settings in its environment and the keys are not
handed to the run, which gets a key of its own that ends with it.

The machine needs what the project's tests need (the .NET SDK, Node.js and so on) and
[mutate.net](installation.md), on the `PATH` of the dashboard's account or named in `Runs:Command`. In a folder project the build
writes to `bin` and `obj` there. The machine-wide Linux service may write only to its own folder, so there use repositories, or
install the dashboard [for your own account](#for-your-own-account).

## Watch a run live

```bash
export MUTATE_DASHBOARD_API_KEY=<key>
dotnet mutate run --dashboard-live --dashboard-url https://mutate.example.com
```

The dashboard's **Live runs** page shows the run at once: what it is doing, how many mutants are tested, the score so far, and each
verdict as it falls, with the survivors on a tab of their own. The report is uploaded at the end, so `--dashboard-live` includes
`--reporter dashboard`. It is off by default:

| Option | `mutate.json` | Environment | What it does |
| --- | --- | --- | --- |
| `--dashboard-live` | `"dashboard": { "live": true }` | `MUTATE_DASHBOARD_LIVE=1` | Turns it on |
| `--no-dashboard-live` | `"dashboard": { "live": false }` | `MUTATE_DASHBOARD_LIVE=0` | Turns it off |
| `--dashboard-live-transport <name>` | `"dashboard": { "liveTransport": "auto" }` | | `auto` (SignalR picks: WebSocket, else HTTP), `websocket` only, or `http` only |

The command line wins over `mutate.json`, and that over the environment.

The run never waits for the dashboard. When the dashboard cannot be reached, mutate.net prints one warning, tries again every 5 seconds and
sends what is missing; the exit code does not change. At most four updates a second are sent. At the end of the run it waits up to 5 seconds
for the last ones.

Live runs are kept in memory, not in the database: after a restart of the dashboard only the uploaded reports are left. Whoever
can read the dashboard can watch them; sending needs the upload key of the project.

## Upload reports

### From mutate.net

Add the `dashboard` reporter and say where the dashboard is. The key is read from `MUTATE_DASHBOARD_API_KEY`
only, never from a file, so it stays in your CI secrets:

```bash
export MUTATE_DASHBOARD_API_KEY=<key>
dotnet mutate run --reporter json,html,dashboard --dashboard-url https://mutate.example.com
```

or in `mutate.json`:

```json
{
  "reporters": ["json", "html", "dashboard"],
  "dashboard": {
    "baseUrl": "https://mutate.example.com",
    "project": "github.com/rafsanulhasan/mutate.net",
    "version": "main",
    "module": "Mutate.Core"
  }
}
```

| Option | mutate.json | Default |
| --- | --- | --- |
| `--dashboard-url <url>` | `dashboard.baseUrl` | `MUTATE_DASHBOARD_URL` |
| `--dashboard-project <name>` | `dashboard.project` | from CI variables, else the `origin` git remote |
| `--dashboard-version <name>` | `dashboard.version` | from CI variables, else the current git branch (the commit on a detached HEAD) |
| `--dashboard-module <name>` | `dashboard.module` | none |

The project and version are detected in this order: the command line, `mutate.json`, then the CI system, then git.

| CI | Project | Version |
| --- | --- | --- |
| GitHub Actions | `GITHUB_SERVER_URL` host + `GITHUB_REPOSITORY` | `GITHUB_HEAD_REF` (pull requests), else `GITHUB_REF_NAME` |
| GitLab CI | `CI_SERVER_HOST` + `CI_PROJECT_PATH` | `CI_MERGE_REQUEST_SOURCE_BRANCH_NAME`, else `CI_COMMIT_REF_NAME` |
| Bitbucket Pipelines | `bitbucket.org/` + `BITBUCKET_REPO_FULL_NAME` | `BITBUCKET_BRANCH`, else `BITBUCKET_TAG` |
| Azure Pipelines | `BUILD_REPOSITORY_URI` | `SYSTEM_PULLREQUEST_SOURCEBRANCH`, else `BUILD_SOURCEBRANCH` (without `refs/heads/` or `refs/tags/`) |

A git remote such as `git@github.com:rafsanulhasan/mutate.net.git` or `https://github.com/rafsanulhasan/mutate.net.git` becomes
`github.com/rafsanulhasan/mutate.net`.

The upload happens after the report files are written. It sends the report together with the text of every mutated
file, so the report page can show the source as the local HTML report does. If the upload fails (no key, the
dashboard is down, the key is refused) mutate.net prints a warning and the exit code does not change.

A GitHub Actions step:

```yaml
- name: Mutation tests
  run: dotnet mutate run --reporter json,html,dashboard --dashboard-url https://mutate.example.com
  env:
    MUTATE_DASHBOARD_API_KEY: ${{ secrets.MUTATE_DASHBOARD_API_KEY }}
```

### Modules

A repository with several projects can upload one report per project, each as a module of the same version
(`--dashboard-module Mutate.Core`). The version's page and badge without a module then combine the latest
report of every module; `?module=<name>` picks one.

## Badges

```markdown
[![Mutation score](https://mutate.example.com/api/badges/github.com/rafsanulhasan/mutate.net/main)](https://mutate.example.com/reports/github.com%2Frafsanulhasan%2Fmutate.net/main)
```

The badge shows the latest score of the version, one decimal, green at or above the high threshold, orange between
the thresholds, red below the low one, and grey "unknown" when there is no report. It is served with
`Cache-Control: no-cache` so GitHub's image proxy picks up new scores. Each project's page shows the snippet for the
selected branch, ready to copy. When [reading needs a sign-in](#ask-for-a-sign-in), badges do too unless `PublicBadges` is on.

## API

Projects and versions may contain slashes. In a URL either encode each as one path segment
(`github.com%2Frafsanulhasan%2Fmutate.net/feature%2Flogin`, what the reporter sends), or, for a `host/owner/repo` project, write
it out: the first three segments are the project and the rest is the version
(`github.com/rafsanulhasan/mutate.net/feature/login`). A project without a dot in its first segment is one segment.

When [reading needs a sign-in](#ask-for-a-sign-in), every `GET` except `/health` needs a key that may read in `X-Api-Key`, and answers `401` without one.

| Method and path | What it does |
| --- | --- |
| `PUT /api/reports/{project}/{version}?module={module}` | Stores a report. Header `X-Api-Key`; body a `mutate-report.json`, optionally with a top-level `sources` object (`{ "<project path>": { "<file>": "<text>" } }`). Answers `200` with `{ href, project, version, module, score }`, `401` for a missing or wrong key, `400` for a body that is not a report, `413` when too large. |
| `GET /api/reports/{project}/{version}?module={module}` | The latest report, as uploaded (`404` when there is none). Without a module: the module-less report, else all modules' latest reports merged. |
| `GET /api/history/{project}/{version}?module={module}&limit={n}` | Score history, oldest first: `uploadedAt`, `module`, `score`, `coveredScore`, `killed`, `survived`, `noCoverage`, `total`, `timeout`, `hitLimit`, `unconfirmed`, `compileError`, `toolVersion`, `scoringRule`. With `scoringRule` 2, `total` and the score include `timeout` and `hitLimit`; with 1, the rule up to preview8, they do not. Default limit 200, at most 1,000. |
| `GET /api/projects` | Every project with its number of versions and uploads and its latest upload's version and score. |
| `GET /api/versions/{project}` | A project's versions and modules with their latest score. |
| `GET /api/badges/{project}/{version}?module={module}` | The SVG badge. |
| `GET /api/sources` | The added projects: where they are, when they were last checked, their problems. |
| `POST /api/sources` | Adds a project. Admin key in `X-Api-Key`; body `{ "folder" or "repository", "name", "branch", "directory", "arguments" }`. Answers `201` with `{ status, project, error }`, `400`, `401`, or `409` when it is there already. |
| `DELETE /api/sources/{project}?reports=true` | Removes an added project; its reports stay unless `reports=true`. |
| `POST /api/checks/{project}` | Looks for new reports now (`202`). |
| `POST /api/runs/{project}` | Runs its mutation tests (`202`), or `403` when runs are off. |
| `GET /api/live`, `GET /api/live/{id}` | The live runs, and one with its latest results. |
| `GET /report-html/{project}/{version}?module={module}` | The HTML report on its own. |
| `GET /health` | `{ "status": "ok", "version": "..." }`. |

Uploading with curl (the report page then lists the mutants without the source, which a plain
`mutate-report.json` does not carry):

```bash
curl -X PUT -H "X-Api-Key: $MUTATE_DASHBOARD_API_KEY" -H "Content-Type: application/json" \
  --data-binary @.mutate/mutate-report.json \
  https://mutate.example.com/api/reports/github.com/rafsanulhasan/mutate.net/main
```

## Storage

Reports are in one table, one row per upload: the key (project, version, module), the time, the counts (so history, lists and
badges never parse a report) and the uploaded JSON. SQLite runs in WAL mode, so pages stay responsive during an
upload. Nothing is deleted; to prune, delete old rows with the `sqlite3` shell, for example
`DELETE FROM reports WHERE uploaded_at < strftime('%s','now','-180 days') * 1000;`.

The storage sits behind a small interface (`IReportStore`), so another database can replace SQLite without touching
the API or the pages.
