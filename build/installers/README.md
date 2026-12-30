# The installers

Everything that creates the installers of mutate.net and its dashboard is in this folder. `build.sh` builds them all on
Linux, for every platform, in `artifacts/installers` (which git ignores), and publishes nothing:

```shell
build/pack.sh                                               # first: the native engines
build/installers/build.sh                                   # everything
build/installers/build.sh artifacts/installers win-x64      # one platform
```

| Folder | Has |
| --- | --- |
| [`mutate-net/`](mutate-net) | mutate.net: `packages.sh` (the steps), `components.tsv` (the parts to choose from), `setup.nsi` (Windows .exe), `install.ps1`, `debian/` (the .deb with everything), `homebrew/`, `winget/`, `npm/` |
| [`dashboard/`](dashboard) | The dashboard: `packages.sh`, `setup.nsi` (Windows .exe, for you or as a service for everyone), `install-dashboard.ps1`, `debian/`, `homebrew/`, `winget/` |
| [`shared/`](shared) | What both use: `msi.mjs` and `msi-pages.wxs` (Windows .msi), `pkg.mjs` and `flat-package.mjs` (macOS .pkg), `install.sh` (Linux and macOS), `common.nsh`, `common.ps1`, `apt-repository.sh`, and three checks, `test-parts.sh`, `test-path.sh` and `test-upgrade.sh` |

For the people who install them, and part of every release's files:

- [installation_guide.md](installation_guide.md): which file is for whom, and how to install, upgrade and remove it.
- [commands.md](commands.md): every command and argument.

They name the version, so change it in both at each release. More background, and the package managers:
[docs/installation.md](../../docs/installation.md). How each file gets to its users:
[docs/publishing-installers.md](../../docs/publishing-installers.md).
