#!/usr/bin/env bash
# Builds the standalone installs: the Windows installers (.exe and .msi), the macOS installer packages (.pkg), the .deb
# packages, the install scripts, the Homebrew formulas, the npm packages, the winget manifests, and a .tar.gz/.zip per
# platform. Publishes nothing.
#
#   build/installers/build.sh [output-folder] [rid...]     (default: artifacts/installers, every platform)
#
# Needs: the .NET 11 SDK, Node.js (npm), makensis, wixl and msibuild (apt install nsis wixl msitools) for win-x64,
# dpkg-deb for linux-*, zip, and the native engines for every platform in artifacts/native, which build/pack.sh builds.
# README.md in this folder says what is where: mutate-net/packages.sh and dashboard/packages.sh have the steps of each.
# RELEASE_URL overrides where the manifests expect the files (default: this version's GitHub release).
# docs/installation.md describes the packages; docs/publishing-installers.md how to publish each of them.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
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

# move_files <from> <to> <pattern>...
move_files() {
  local from="$1" to="$2" pattern
  shift 2
  for pattern in "$@"; do
    find "$from" -mindepth 1 -maxdepth 1 -name "$pattern" -exec mv -t "$to" {} +
  done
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

# archive <rid> <product>: packs <stage>/<rid>/archive/<product>-<version>-<rid>.
archive() {
  local rid="$1" name="$2-$version-$1" folder="$stage/$1/archive"
  if [[ "$rid" == win-* ]]; then
    (cd "$folder" && zip -qr -9 - "$name") > "$out/$name.zip"
  else
    tar -C "$folder" --owner=0 --group=0 --numeric-owner --sort=name -czf "$out/$name.tar.gz" "$name"
  fi
}

# The NSIS commands that delete exactly the files of a folder, then its folders if nothing else is in them: the
# uninstaller must not touch what the user put there.
uninstall_commands() {
  (cd "$1" && find . -type f -printf '%P\n' | sort -u | sed -e 's|/|\\|g' -e 's|.*|Delete "$INSTDIR\\&"|')
  (cd "$1" && find . -mindepth 1 -depth -type d -printf '%P\n' | sed -e 's|/|\\|g' -e 's|.*|RMDir "$INSTDIR\\&"|')
}

# setup <rid> <product> <script> [define...]: a Windows .exe installer.
setup() {
  local rid="$1" product="$2" script="$3"
  shift 3
  makensis -V2 -INPUTCHARSET UTF8 "-X!addincludedir $here/shared" "-DVERSION=$version" "-DFILE_VERSION=$numbers" "$@" \
    "-DOUTPUT=$out/$product-$version-$rid-setup.exe" "$script"
}

# windows_package <rid> <product>: the same as a Windows Installer package, for whoever cannot run an .exe installer.
windows_package() {
  local rid="$1" product="$2" folder="$stage/$1/msi/$2" query
  mkdir -p "$folder"
  node "$here/shared/msi.mjs" --product "$product" --version "$version" --stage "$stage/$rid" --out "$folder/product.wxs"
  (cd "$folder" && wixl -a x64 --ext ui -o product.msi product.wxs "$here/shared/msi-pages.wxs")
  while read -r query; do msibuild "$folder/product.msi" -q "$query"; done < "$folder/product.sql"
  install -m 644 "$folder/product.msi" "$out/$product-$version-$rid.msi"
}

# macos_package <rid> <product>
macos_package() {
  node "$here/shared/pkg.mjs" --product "$2" --version "$version" --rid "$1" --stage "$stage/$1" --script "$out/install.sh" \
    --out "$out/$2-$version-$1.pkg"
}

libraries="libc6 (>= 2.27), libgcc-s1 | libgcc1, libstdc++6, ca-certificates"

# deb <package> <architecture> <folder> <depends> <summary> [extra control line]
deb() {
  local package="$1" architecture="$2" folder="$3" target="$out/deb"
  # The parts of the CLI are for an apt repository, which picks the ones that belong together; these are whole.
  [[ "$package" != mutate-dashboard && "$package" != mutate-net-standalone ]] || target="$out"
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
    echo " mutate.net is a fast, cross-platform, polyglot mutation testing tool for .NET,"
    echo " JavaScript/TypeScript, Python, Go and Rust: it makes small deliberate bugs in"
    echo " your code and checks that a test fails."
  } > "$folder/DEBIAN/control"
  dpkg-deb --root-owner-group -Zxz --build "$folder" "$target/${package}_${version}_$architecture.deb" >/dev/null
}

# powershell_script <file>: it runs the Windows installer, and install.sh elsewhere.
powershell_script() {
  sed -e "/^@COMMON@\$/{r $here/shared/common.ps1" -e 'd}' "$1" |
    sed -e "s|@VERSION@|$version|g" -e "s|@URL@|$release_url|g" > "$out/$(basename "$1")"
}

# install.sh, which picks the parts out of the archives: what it has to know about each.
install_script() {
  local id
  sed -e "s|@VERSION@|$version|g" -e "s|@URL@|$release_url|g" \
    -e '/^@COMPONENTS@$/{r '<(for id in "${components[@]}"; do echo "$id|${requires[$id]:--}"; done) -e 'd}' \
    -e '/^@FILES@$/{r '<(for id in "${components[@]}"; do [[ -z "$(files_of "$id")" ]] || echo "    $id) echo '$(files_of "$id")' ;;"; done) -e 'd}' \
    "$here/shared/install.sh" > "$out/install.sh"
  chmod 755 "$out/install.sh"
}

sha() { sha256sum "$out/$1" | cut -d' ' -f1; }

# Fills a template's @NAME@ fields. The field of a file that was not built stays, so the manifests of a partial
# build are not valid and cannot be published by mistake.
fill() {
  local template="$1" target="$2" rid file
  mkdir -p "$(dirname "$target")"
  sed -e "s|@VERSION@|$version|g" -e "s|@URL@|$release_url|g" -e "s|@DATE@|$(date -u +%F)|g" "$template" \
    -e '/^@OPTIONS@$/{r '<(homebrew_components options) -e 'd}' -e '/^@PARTS@$/{r '<(homebrew_components parts) -e 'd}' > "$target"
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
  for template in "$here"/{mutate-net,dashboard}/homebrew/*.rb; do
    fill "$template" "$out/homebrew/Formula/$(basename "$template")"
  done
  # microsoft/winget-pkgs keeps RafsanulHasan.MutateNet under manifests/r/RafsanulHasan/MutateNet/<version>/.
  for template in "$here"/{mutate-net,dashboard}/winget/*.yaml; do
    package="$(basename "$template" .yaml)"
    package="${package%.installer}"
    package="${package%.locale.en-US}"
    fill "$template" "$out/winget/manifests/r/${package//.//}/$version/$(basename "$template")"
  done
}

source "$here/mutate-net/packages.sh"
source "$here/dashboard/packages.sh"

mkdir -p "$out/npm" "$out/deb"
install_script
powershell_script "$here/mutate-net/install.ps1"
powershell_script "$here/dashboard/install-dashboard.ps1"
for rid in "${rids[@]}"; do
  echo "Building the standalone packages for $rid"
  stage_cli "$rid"
  stage_dashboard "$rid"
  # The dashboard first: the Windows installer of mutate.net has the dashboard's inside.
  for product in dashboard cli; do
    "${product}_archive" "$rid"
    case "$rid" in
      win-*) "${product}_windows" "$rid" ;;
      osx-*) "${product}_macos" "$rid" ;;
      linux-*) "${product}_debian" "$rid" ;;
    esac
  done
  npm_platform_package "$rid"
done
npm_main_package
manifests
(cd "$out" && find . -maxdepth 1 -type f ! -name SHA256SUMS -printf '%f\n' | sort | xargs sha256sum > SHA256SUMS)
echo "Packages are in $out"
