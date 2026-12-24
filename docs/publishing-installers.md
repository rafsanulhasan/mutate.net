# Publishing the installers

`build/installers/build.sh` builds every package and publishes none. This page is how each one gets to its users: once to set
the channel up, then per release. The .NET tool has its own path, the [Release workflow](../.github/workflows/release.yml).

Do them in this order. winget and Homebrew download from the GitHub release, so it has to exist first, with the files of
the same build: their manifests hold the checksums.

| Channel | Account | Secret or key | Hosted by | Depends on |
| --- | --- | --- | --- | --- |
| GitHub release | GitHub | None | GitHub | |
| winget | GitHub, and Microsoft's CLA | None | The GitHub release | GitHub release |
| Homebrew | GitHub | None | A repository `homebrew-mutate`, and the GitHub release | GitHub release |
| apt | GitHub (or any static host) | A GPG signing key | A repository `mutate-apt` with GitHub Pages | |
| npm | npmjs.com, with 2FA | None with Trusted Publishing; a login for the first publish | npm | GitHub Actions, for Trusted Publishing only |

## Build

Run `build/pack.sh` and `build/installers/build.sh`, or the [Installers workflow](../.github/workflows/installers.yml) by hand
and download its artifact. Keep the one output folder for all channels.

## GitHub release

Attach the files at the top of `artifacts/installers` to the release `v<version>`:

```shell
find artifacts/installers -maxdepth 1 -type f -print0 | xargs -0 gh release upload v1.0.0-preview7
```

With the repository variable `RELEASE_INSTALLERS` set to `true`, the Installers workflow builds and attaches them when a
release is published. Use one or the other: two builds have different checksums.

`install.sh`, which installs on Linux and macOS without root, is one of these files: it downloads the archives of its own
release, so it works once they are attached; so do `install.ps1` and `install-dashboard.ps1`. `docs/installation.md`, the README and the
two guides in `build/installers` (`installation_guide.md` and `commands.md`, attach them too) name the version: change it at each release.

Of the `.deb` packages, the release has the two that work alone: `mutate-net-standalone` with everything, and `mutate-dashboard`. The
packages of the parts, in `artifacts/installers/deb`, are only useful in an apt repository.

The `.msi` and `.pkg` files are built on Linux by `msi.mjs` and `pkg.mjs` in `build/installers/shared`. None of the installers is
signed: the Windows ones would need a code-signing certificate, the `.pkg` ones an Apple Developer ID and notarization. The `.pkg` files have
not been tested on a Mac; keep that in the release description until someone has.

## winget

The manifests are in `artifacts/installers/winget`. On Windows, `winget validate <folder>` and
`winget install --manifest <folder>` (after `winget settings --enable LocalManifestFiles`) try them. Then fork
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), copy one package's folder in and open a pull request:
one package and one version each, so the CLI and the dashboard are two. A first-time contributor signs Microsoft's CLA in the
pull request. Microsoft's checks install the package and scan it for malware.

A code-signing certificate is not required, but without one SmartScreen warns people who download the installer by hand.
To sign, sign the two `-setup.exe` files before their checksums go into the manifests.

## Homebrew

Create the public repository `rafsanulhasan/homebrew-mutate` (the `homebrew-` prefix is what makes
`rafsanulhasan/mutate/...` work) and push `artifacts/installers/homebrew/Formula` to it. Each release replaces the two
files. No Apple account is needed: Homebrew does not quarantine what it installs, and the arm64 programs carry the ad-hoc
signature that macOS asks for.

Homebrew's own repository, homebrew-core, is not an option for these formulas: it builds from source and allows no options.

## apt

Once: make a signing key, keep a backup of it offline, and create the public repository `rafsanulhasan/mutate-apt` with
GitHub Pages on.

```shell
gpg --quick-generate-key "mutate.net packages" ed25519 sign 2y
```

Per release, with that repository cloned next to this one:

```shell
build/installers/shared/apt-repository.sh artifacts/installers ../mutate-apt <key id>
```

Commit and push it. GitHub refuses files over 100 MB (the largest package is 35 MB) and Pages sites should stay under
1 GB, about five releases: delete old files from `pool/` and run the script again.

## npm

Once: create the free organization `mutate-net` on npmjs.com, which owns the `@mutate-net` scope. Trusted Publishing is set
in a package's settings, so the first version of each package is published by hand, the platform packages first:

```shell
npm login
for package in artifacts/installers/npm/mutate-net-{win,linux,darwin}-*.tgz artifacts/installers/npm/mutate-net-[0-9]*.tgz; do
  npm publish "./$package" --access public --tag latest
done
```

Then add a trusted publisher to each of the six packages (GitHub Actions, `rafsanulhasan/mutate.net`, workflow
`installers.yml`) and set the repository variables `RELEASE_INSTALLERS` and `PUBLISH_NPM` to `true`; the workflow publishes to
npm only when both are. Later releases publish themselves.
