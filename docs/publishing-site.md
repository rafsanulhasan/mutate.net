# The website

`src/Mutate.Site` builds the website from the Markdown files of this repository, so the docs are written once. The numbers
on the landing page come from the docs too: the version, the tagline and the languages from the README, the times
and mutants of mutate.net, Mutato and Stryker.NET from [benchmarks.md](benchmarks.md) and [comparison.md](comparison.md).

```shell
dotnet run --project src/Mutate.Site        # writes artifacts/site
python3 -m http.server -d artifacts/site    # shows it on http://localhost:8000
```

The build stops, and names every problem, when a link leads nowhere or when a number it needs is no longer in the docs.

| Path | What it is |
| --- | --- |
| `site/site.json` | The address, the menu, and the files that stay off the site. A new file in `docs/` that is not named there goes to the group "More". |
| `site/home.html`, `features.html`, `layout.html`, `404.html` | The pages that are not Markdown. `{{name}}` is filled in by the generator. |
| `site/demo.json` | The mutants to try on the landing page, with the verdicts of two real runs |
| `site/assets` | Styles, scripts, fonts and pictures, copied as they are |

## Tests

```shell
npm ci --prefix site && npm test --prefix site          # the scripts, in Vitest with jsdom
dotnet test --project tests/Mutate.Site.Tests           # the generator, and the site of this repository
dotnet test --project tests/Mutate.Site.BrowserTests    # every page in Chromium, on a phone and on a desktop
```

mutate.net mutates its own website. Both runs kill every mutant:

```shell
dotnet mutate --project src/Mutate.Site --test-project tests/Mutate.Site.Tests --output .mutate/site --force
dotnet mutate --project site/package.json --mutate 'assets/*.js' --output .mutate/site-js --force
```

`--force` matters after a change to `TestRepository.cs`: a verdict is reused while the classes of its tests are
unchanged, and that file is a helper of them ([incremental.md](incremental.md#when-a-verdict-is-reused)).

## Publish

The site lives on the branch `gh-pages`. Publish it from the commit of a release, because `main` already describes what the
next version will have:

```shell
git checkout v<version>
build/publish-site.sh          # builds it and says what would change
build/publish-site.sh --push   # publishes it
```

Once, after the first push: in the repository's Settings, under Pages, choose "Deploy from a branch", `gh-pages` and `/ (root)`.
The address is <https://rafsanulhasan.github.io/mutate.net/>.

With the repository variable `PUBLISH_SITE` set to `true`, the [Website workflow](../.github/workflows/site.yml) does the same
for each `v*` tag.

## Refresh the demo and the sample report

The verdicts in `site/demo.json` and the report in `site/assets/sample-report.html` are from the Calculator sample. The build
stops when a line of the demo has changed in the sample. Then run both again:

```shell
dotnet mutate --project samples/Calculator/csharp/Calculator --test-project samples/Calculator/csharp/Calculator.UnitTests --output .mutate/unit --reporter json,html --force
dotnet mutate --project samples/Calculator/csharp/Calculator --test-project samples/Calculator/csharp/Calculator.UnitTests --test-project samples/Calculator/csharp/Calculator.IntegrationTests --output .mutate/all --reporter json --force
```

In `demo.json`, `unit` is the test that killed the mutant in the first run and `all` the one in the second; `null` means that it survived.
The HTML report of the first run is the sample report, and `site/assets/report.png` is a picture of it.
