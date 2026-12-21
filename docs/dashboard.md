# The mutate.net dashboard

The dashboard keeps the reports of your mutation runs in one place: every upload is stored, so you can see a
branch's score over time, open any version's latest report in the browser, and put a live mutation score badge in
a README. It plays the part of the [Stryker Dashboard](https://dashboard.stryker-mutator.io), but it is mutate.net's
own and you host it yourself: one small ASP.NET Core app with one SQLite file, no other services.

- **Source:** `src/Mutate.Dashboard` (not part of the `dotnet-mutate` package).
- **Upload:** `dotnet mutate run --reporter dashboard` (or `PUT /api/reports/...` with any HTTP client).
- **Pages:** a project list, a page per project with its branches and a score history chart, and a report page
  that shows the same HTML report the tool writes (`mutate-report.html`), source included.

## Run it

### With dotnet

Needs the .NET 11 SDK (the repository's `global.json`).

```bash
export Dashboard__ApiKeys="$(openssl rand -hex 24)"   # keep it: CI needs it to upload
dotnet run --project src/Mutate.Dashboard -c Release --urls http://0.0.0.0:5000
```

Reports go to `src/Mutate.Dashboard/data/dashboard.db` unless `Dashboard__Database` points elsewhere. To run a
build instead of the source:

```bash
dotnet publish src/Mutate.Dashboard -c Release -o /opt/mutate-dashboard
cd /opt/mutate-dashboard && Dashboard__ApiKeys=<key> ASPNETCORE_URLS=http://0.0.0.0:5000 ./mutate-dashboard
```

### With Docker

Build from the repository root (the image needs `Directory.Build.props` and `src/Mutate.Core`):

```bash
docker build -f src/Mutate.Dashboard/Dockerfile -t mutate-dashboard .
docker run -d --name mutate-dashboard -p 8080:8080 \
  -v mutate-dashboard:/data \
  -e Dashboard__ApiKeys=<key> \
  mutate-dashboard
```

The image listens on port 8080, runs as a non-root user, keeps the database in the `/data` volume
(`/data/dashboard.db`) and has a health check (`GET /health`). Back up the volume to back up every report.

Behind a reverse proxy that terminates TLS, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so the links the
dashboard writes (the upload answer, the badge snippet) use the public `https://` address.

## Configuration

Settings live in the `Dashboard` section of `appsettings.json`, or in environment variables named
`Dashboard__<Setting>` (two underscores for each level).

| Setting | Default | What it does |
| --- | --- | --- |
| `Database` | `data/dashboard.db` | The SQLite file. A relative path is relative to the content root: the current folder, or the project folder under `dotnet run`. |
| `ApiKeys` | none | Keys that may upload for any project. An array, or one comma-separated value (`Dashboard__ApiKeys=key1,key2`). |
| `ProjectApiKeys` | none | Keys that may upload for one project only: `[{ "Project": "github.com/owner/repo", "Key": "..." }]` (`Dashboard__ProjectApiKeys__0__Project`, `Dashboard__ProjectApiKeys__0__Key`). |
| `Thresholds:High` | `80` | A score at or above this is good: green badge and score. |
| `Thresholds:Low` | `60` | A score below this is bad: red. Between the two: orange. |
| `MaxReportBytes` | `52428800` | The largest upload accepted (50 MB). |

```json
{
  "Dashboard": {
    "Database": "/var/lib/mutate-dashboard/dashboard.db",
    "ApiKeys": ["sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08"],
    "ProjectApiKeys": [{ "Project": "github.com/acme/payments", "Key": "payments-team-key" }],
    "Thresholds": { "High": 85, "Low": 65 }
  }
}
```

### API keys

Uploads need a key in the `X-Api-Key` header; reading (pages, reports, badges) needs none, so put the dashboard on
a private network or behind your own sign-in if the reports must not be public. With no key configured the
dashboard accepts no uploads at all, and says so in its log at start-up.

Keys are never kept in memory as given: each is hashed with SHA-256 at start-up and an upload's key is hashed and
compared with every configured hash in constant time. To keep the key itself out of configuration too, configure
its hash instead, written `sha256:<64 hex digits>`:

```bash
dotnet run --project src/Mutate.Dashboard -- hash-key <key>      # or: printf %s '<key>' | sha256sum
```

A global key works for every project; a project key only for its project (compared without regard to case).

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
    "project": "github.com/acme/payments",
    "version": "main",
    "module": "Payments.Core"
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
| Azure Pipelines | `BUILD_REPOSITORY_URI` | `SYSTEM_PULLREQUEST_SOURCEBRANCH`, else `BUILD_SOURCEBRANCH` (without `refs/heads/`) |

A git remote such as `git@github.com:acme/payments.git` or `https://github.com/acme/payments.git` becomes
`github.com/acme/payments`.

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
(`--dashboard-module Payments.Core`). The version's page and badge without a module then combine the latest
report of every module; `?module=<name>` picks one.

## Badges

```markdown
[![Mutation score](https://mutate.example.com/api/badges/github.com/acme/payments/main)](https://mutate.example.com/reports/github.com%2Facme%2Fpayments/main)
```

The badge shows the latest score of the version, one decimal, green at or above the high threshold, orange between
the thresholds, red below the low one, and grey "unknown" when there is no report. It is served with
`Cache-Control: no-cache` so GitHub's image proxy picks up new scores. Each project's page shows the snippet for the
selected branch, ready to copy.

## API

Projects and versions may contain slashes. In a URL either encode each as one path segment
(`github.com%2Facme%2Fpayments/feature%2Flogin`, what the reporter sends), or, for a `host/owner/repo` project, write
it out: the first three segments are the project and the rest is the version
(`github.com/acme/payments/feature/login`). A project without a dot in its first segment is one segment.

| Method and path | What it does |
| --- | --- |
| `PUT /api/reports/{project}/{version}?module={module}` | Stores a report. Header `X-Api-Key`; body a `mutate-report.json`, optionally with a top-level `sources` object (`{ "<project path>": { "<file>": "<text>" } }`). Answers `200` with `{ href, project, version, module, score }`, `401` for a missing or wrong key, `400` for a body that is not a report, `413` when too large. |
| `GET /api/reports/{project}/{version}?module={module}` | The latest report, as uploaded (`404` when there is none). Without a module: the module-less report, else all modules' latest reports merged. |
| `GET /api/history/{project}/{version}?module={module}&limit={n}` | Score history, oldest first: `uploadedAt`, `module`, `score`, `coveredScore`, `killed`, `survived`, `timeout`, `noCoverage`, `total`, `toolVersion`. Default limit 200. |
| `GET /api/projects` | Every project with its number of versions and uploads and its latest upload's version and score. |
| `GET /api/versions/{project}` | A project's versions and modules with their latest score. |
| `GET /api/badges/{project}/{version}?module={module}` | The SVG badge. |
| `GET /health` | `{ "status": "ok", "version": "..." }`. |

Uploading with curl (the report page then lists the mutants without the source, which a plain
`mutate-report.json` does not carry):

```bash
curl -X PUT -H "X-Api-Key: $MUTATE_DASHBOARD_API_KEY" -H "Content-Type: application/json" \
  --data-binary @.mutate/mutate-report.json \
  https://mutate.example.com/api/reports/github.com/acme/payments/main
```

## Storage

One table, one row per upload: the key (project, version, module), the time, the counts (so history, lists and
badges never parse a report) and the uploaded JSON. SQLite runs in WAL mode, so pages stay responsive during an
upload. Nothing is deleted; to prune, delete old rows with the `sqlite3` shell, for example
`DELETE FROM reports WHERE uploaded_at < strftime('%s','now','-180 days') * 1000;`.

The storage sits behind a small interface (`IReportStore`), so another database can replace SQLite without touching
the API or the pages.
