#!/usr/bin/env bash
# Builds the standalone installs: the Windows installers, the .deb packages, the Homebrew formulas, the npm packages,
# the winget manifests, and a .tar.gz/.zip per platform. Publishes nothing.
#
#   build/installers.sh [output-folder] [rid...]     (default: artifacts/installers, every platform)
#
# Needs: the .NET 11 SDK, Node.js (npm), makensis (apt install nsis) for win-x64, dpkg-deb for linux-*, zip, and the
# native engines for every platform in artifacts/native, which build/pack.sh builds.
# RELEASE_URL overrides where the manifests expect the files (default: this version's GitHub release).
# docs/installation.md describes the packages; docs/publishing-installers.md how to publish each of them.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
here="$root/build/installers"
out="${1:-$root/artifacts/installers}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
shift || true
rids=("$@")
[[ ${#rids[@]} -gt 0 ]] || rids=(win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64)
native="$root/artifacts/native"
stage="$(mktemp -d "${TMPDIR:-/tmp}/mutate-installers.XXXXXX")"
trap 'rm -rf "${stage:?}"' EXIT

[[ -d "$native/js/native" ]] || { echo "No native engines in $native: run build/pack.sh first." >&2; exit 1; }

# 1.0.0.0-preview7 in Directory.Build.props is 1.0.0-preview7 for people, npm and NuGet, and 1.0.0~preview7 for
# Debian, where ~ sorts a preview before its release.
property() { sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" "$root/Directory.Build.props"; }
numbers="$(property VersionPrefix)"
suffix="$(property VersionSuffix)"
version="${numbers%.0}${suffix:+-$suffix}"
deb_version="${numbers%.0}${suffix:+~$suffix}"
release_url="${RELEASE_URL:-https://github.com/rafsanulhasan/mutate.net/releases/download/v$version}"

# The optional parts of the CLI. Everything that is in none of them is the core.
components=(csharp fsharp js rust go python)
declare -A summary=(
  [csharp]="C# support (Roslyn)"
  [fsharp]="F# support (FSharp.Compiler.Service)"
  [js]="JavaScript and TypeScript support (Vitest, Jest)"
  [rust]="Rust support (cargo test)"
  [go]="Go support (go test)"
  [python]="Python support (pytest)"
)
csharp_files=('Microsoft.CodeAnalysis.*' 'Microsoft.Build.*' Microsoft.NET.StringTools.dll 'Mono.Cecil.*' Humanizer.dll 'BuildHost-*')
fsharp_files=('FSharp.*')

# Publishes the CLI for a platform and splits it: <stage>/<rid>/parts/<component>/ holds each part's files at their
# final relative path, so installing parts is copying their folders over each other.
stage_cli() {
  local rid="$1" parts="$stage/$1/parts" part pattern
  local app="$parts/core"
  mkdir -p "$app"
  dotnet publish "$root/src/Mutate.App/Mutate.App.csproj" -r "$rid" -c Release -o "$app" -v quiet \
    -p:PublishSingleFile=false -p:MutateNativeRoot="$native"
  find "$app" -maxdepth 1 -name '*.xml' -delete
  for part in "${components[@]}"; do
    mkdir -p "$parts/$part/components"
    : > "$parts/$part/components/$part"
  done
  for pattern in "${csharp_files[@]}"; do
    find "$app" -mindepth 1 -maxdepth 1 -name "$pattern" -exec mv -t "$parts/csharp" {} +
  done
  for pattern in "${fsharp_files[@]}"; do
    find "$app" -mindepth 1 -maxdepth 1 -name "$pattern" -exec mv -t "$parts/fsharp" {} +
  done
  mv "$app/js" "$parts/js/js"
  for part in js rust go python; do
    mkdir -p "$parts/$part/$part/native"
    cp -r "$native/$part/native/$rid" "$parts/$part/$part/native/"
  done
  cp "$root/LICENSE" "$app/LICENSE"
  normalize_modes "$parts"
}

stage_dashboard() {
  local rid="$1" folder="$stage/$1/dashboard"
  dotnet publish "$root/src/Mutate.Dashboard/Mutate.Dashboard.csproj" -r "$rid" --self-contained -c Release -o "$folder" -v quiet
  find "$folder" -maxdepth 1 \( -name '*.xml' -o -name '*.pdb' \) -delete
  cp "$root/LICENSE" "$folder/LICENSE"
  normalize_modes "$folder"
}

# Data files 644, programs and folders 755, whatever the umask and the build left.
normalize_modes() {
  find "$1" -type d -exec chmod 755 {} +
  find "$1" -type f -exec chmod 644 {} +
  find "$1" -type f \( -name mutate -o -name mutate-dashboard -o -name createdump -o -name 'mutate-*-core' \) -exec chmod 755 {} +
}

# The line in components/core: how to add a part that was left out (see InstalledComponents.cs).
write_hint() {
  mkdir -p "$1/components"
  echo "$2" > "$1/components/core"
}

# Copies parts over each other into one folder.
assemble() {
  local rid="$1" target="$2" part
  shift 2
  mkdir -p "$target"
  for part in "$@"; do
    cp -a "$stage/$rid/parts/$part/." "$target/"
  done
}

archives() {
  local rid="$1" name folder="$stage/$1/archive"
  assemble "$rid" "$folder/mutate-net-$version-$rid" core "${components[@]}"
  write_hint "$folder/mutate-net-$version-$rid" "Extract the archive again: it has every component."
  mkdir -p "$folder/mutate-dashboard-$version-$rid"
  cp -a "$stage/$rid/dashboard/." "$folder/mutate-dashboard-$version-$rid/"
  for name in "mutate-net-$version-$rid" "mutate-dashboard-$version-$rid"; do
    if [[ "$rid" == win-* ]]; then
      (cd "$folder" && zip -qr -9 - "$name") > "$out/$name.zip"
    else
      tar -C "$folder" --owner=0 --group=0 --numeric-owner --sort=name -czf "$out/$name.tar.gz" "$name"
    fi
  done
}

# The NSIS commands that delete exactly the files of a folder, then its folders if nothing else is in them: the
# uninstaller must not touch what the user put there.
uninstall_commands() {
  (cd "$1" && find . -type f -printf '%P\n' | sort -u | sed -e 's|/|\\|g' -e 's|.*|Delete "$INSTDIR\\&"|')
  (cd "$1" && find . -mindepth 1 -depth -type d -printf '%P\n' | sed -e 's|/|\\|g' -e 's|.*|RMDir "$INSTDIR\\&"|')
}

windows_installers() {
  local rid="$1" part
  write_hint "$stage/$rid/parts/core" "Add it: run the mutate.net installer again and tick it, or pass it /COMPONENTS=all."
  for part in core "${components[@]}"; do
    uninstall_commands "$stage/$rid/parts/$part"
  done > "$stage/$rid/parts/uninstall.nsh"
  uninstall_commands "$stage/$rid/dashboard" > "$stage/$rid/dashboard-uninstall.nsh"
  makensis -V2 -INPUTCHARSET UTF8 "-DVERSION=$version" "-DFILE_VERSION=$numbers" "-DPARTS=$stage/$rid/parts" \
    "-DOUTPUT=$out/mutate-net-$version-$rid-setup.exe" "$here/windows/mutate-net.nsi"
  makensis -V2 -INPUTCHARSET UTF8 "-DVERSION=$version" "-DFILE_VERSION=$numbers" "-DFILES=$stage/$rid/dashboard" \
    "-DOUTPUT=$out/mutate-dashboard-$version-$rid-setup.exe" "$here/windows/mutate-dashboard.nsi"
}

# deb <package> <architecture> <folder> <depends> <summary> [extra control line]
deb() {
  local package="$1" architecture="$2" folder="$3"
  mkdir -p "$folder/DEBIAN" "$folder/usr/share/doc/$package"
  install -m 644 "$root/LICENSE" "$folder/usr/share/doc/$package/copyright"
  {
    echo "Package: $package"
    echo "Version: $deb_version"
    echo "Architecture: $architecture"
    echo "Maintainer: Rafsanul Hasan <rafsanulhasan@users.noreply.github.com>"
    echo "Installed-Size: $(du -sk --exclude=DEBIAN "$folder" | cut -f1)"
    echo "Depends: $4"
    [[ -z "${6:-}" ]] || echo "$6"
    echo "Section: devel"
    echo "Priority: optional"
    echo "Homepage: https://github.com/rafsanulhasan/mutate.net"
    echo "Description: $5"
    echo " mutate.net is a mutation testing tool for C#, F#, JavaScript/TypeScript, Rust, Go"
    echo " and Python: it makes small deliberate bugs in your code and checks that a test fails."
  } > "$folder/DEBIAN/control"
  dpkg-deb --root-owner-group -Zxz --build "$folder" "$out/${package}_${version}_$architecture.deb" >/dev/null
}

debian_packages() {
  local rid="$1" architecture=amd64 part folder depends all="" debs="$stage/$1/deb"
  local libraries="libc6 (>= 2.27), libgcc-s1 | libgcc1, libstdc++6, ca-certificates"
  [[ "$rid" == linux-arm64 ]] && architecture=arm64

  folder="$debs/core"
  assemble "$rid" "$folder/usr/lib/mutate-net" core
  write_hint "$folder/usr/lib/mutate-net" "Add it: sudo apt install mutate-net-{0}"
  mkdir -p "$folder/usr/bin"
  ln -s ../lib/mutate-net/mutate "$folder/usr/bin/mutate"
  deb mutate-net-core "$architecture" "$folder" "$libraries" "mutation testing tool, without any language" "Recommends: git"

  for part in "${components[@]}"; do
    folder="$debs/$part"
    assemble "$rid" "$folder/usr/lib/mutate-net" "$part"
    depends="mutate-net-core (= $deb_version)"
    [[ "$part" == fsharp ]] && depends+=", mutate-net-csharp (= $deb_version)"
    deb "mutate-net-$part" "$architecture" "$folder" "$depends" "mutation testing: ${summary[$part]}"
    all+="${all:+, }mutate-net-$part (= $deb_version)"
  done
  deb mutate-net "$architecture" "$debs/all" "$all" "mutation testing tool, with every language"

  folder="$debs/dashboard"
  mkdir -p "$folder/usr/lib/mutate-dashboard" "$folder/usr/bin" "$folder/DEBIAN"
  cp -a "$stage/$rid/dashboard/." "$folder/usr/lib/mutate-dashboard/"
  ln -s ../lib/mutate-dashboard/mutate-dashboard "$folder/usr/bin/mutate-dashboard"
  install -m 755 "$here/debian/dashboard.postinst" "$folder/DEBIAN/postinst"
  install -m 755 "$here/debian/dashboard.prerm" "$folder/DEBIAN/prerm"
  install -m 755 "$here/debian/dashboard.postrm" "$folder/DEBIAN/postrm"
  deb mutate-dashboard "$architecture" "$folder" "$libraries" "dashboard for mutate.net reports, as a service"
}

# npm takes JavaScript/TypeScript support only: one package per platform with the program, and mutate-net, which
# depends on all of them (npm installs the one that fits) and starts it.
npm_platform_package() {
  local rid="$1" os cpu libc="" folder="$stage/$1/npm"
  case "$rid" in
    win-x64) os=win32 cpu='"x64", "arm64"' ;; # Windows on Arm runs x64 programs
    linux-x64) os=linux cpu='"x64"' libc=$'\n  "libc": ["glibc"],' ;;
    linux-arm64) os=linux cpu='"arm64"' libc=$'\n  "libc": ["glibc"],' ;;
    osx-x64) os=darwin cpu='"x64"' ;;
    osx-arm64) os=darwin cpu='"arm64"' ;;
  esac
  assemble "$rid" "$folder/app" core js
  write_hint "$folder/app" "The npm package is for JavaScript and TypeScript; for the rest see https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md"
  cp "$root/LICENSE" "$folder/LICENSE"
  echo "The $rid program of [mutate-net](https://www.npmjs.com/package/mutate-net). Install that package instead." > "$folder/README.md"
  cat > "$folder/package.json" <<JSON
{
  "name": "@mutate-net/${rid/osx/darwin}",
  "version": "$version",
  "description": "The $rid program of mutate-net, the mutation testing tool.",
  "license": "MIT",
  "repository": { "type": "git", "url": "git+https://github.com/rafsanulhasan/mutate.net.git" },
  "os": ["$os"],
  "cpu": [$cpu],$libc
  "preferUnplugged": true,
  "files": ["app"]
}
JSON
  npm pack --silent --pack-destination "$out/npm" "$folder" >/dev/null
}

npm_main_package() {
  local folder="$stage/npm"
  mkdir -p "$folder"
  cp "$here/npm/package.json" "$here/npm/README.md" "$here/npm/mutate-net.js" "$root/LICENSE" "$folder/"
  sed -i "s/0\.0\.0-version/$version/g" "$folder/package.json"
  npm pack --silent --pack-destination "$out/npm" "$folder" >/dev/null
}

sha() { sha256sum "$out/$1" | cut -d' ' -f1; }

# Fills a template's @NAME@ fields. The field of a file that was not built stays, so the manifests of a partial
# build are not valid and cannot be published by mistake.
fill() {
  local template="$1" target="$2" rid file
  mkdir -p "$(dirname "$target")"
  sed -e "s|@VERSION@|$version|g" -e "s|@URL@|$release_url|g" -e "s|@DATE@|$(date -u +%F)|g" "$template" > "$target"
  for file in mutate-net mutate-dashboard; do
    for rid in linux-x64 linux-arm64 osx-x64 osx-arm64; do
      [[ -f "$out/$file-$version-$rid.tar.gz" ]] || continue
      sed -i "s|@SHA_${file}_$rid@|$(sha "$file-$version-$rid.tar.gz")|g" "$target"
    done
    [[ -f "$out/$file-$version-win-x64-setup.exe" ]] || continue
    sed -i "s|@SHA_${file}_setup@|$(sha "$file-$version-win-x64-setup.exe" | tr a-f A-F)|g" "$target"
  done
}

manifests() {
  local template package
  for template in "$here"/homebrew/*.rb; do
    fill "$template" "$out/homebrew/Formula/$(basename "$template")"
  done
  # microsoft/winget-pkgs keeps RafsanulHasan.MutateNet under manifests/r/RafsanulHasan/MutateNet/<version>/.
  for template in "$here"/winget/*.yaml; do
    package="$(basename "$template" .yaml)"
    package="${package%.installer}"
    package="${package%.locale.en-US}"
    fill "$template" "$out/winget/manifests/r/${package//.//}/$version/$(basename "$template")"
  done
}

mkdir -p "$out/npm"
for rid in "${rids[@]}"; do
  echo "Building the standalone packages for $rid"
  stage_cli "$rid"
  stage_dashboard "$rid"
  archives "$rid"
  npm_platform_package "$rid"
  case "$rid" in
    win-*) windows_installers "$rid" ;;
    linux-*) debian_packages "$rid" ;;
  esac
done
npm_main_package
manifests
(cd "$out" && find . -maxdepth 1 -type f ! -name SHA256SUMS -printf '%f\n' | sort | xargs sha256sum > SHA256SUMS)
echo "Packages are in $out"
