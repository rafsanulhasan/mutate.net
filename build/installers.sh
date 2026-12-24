#!/usr/bin/env bash
# Builds the standalone installs: the Windows installers, the install script for Linux and macOS, the .deb packages, the Homebrew formulas, the npm packages,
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

# The optional parts of the CLI (components.tsv has the columns), in the order the installers show them. Everything
# that is in none of them is the core. Runners, frameworks and most reporters are a few KB of code that others share,
# so their part is only the marker file that turns them on (see InstalledComponents.cs).
components=()
declare -A requires=() group=() title=() description=()
while IFS='|' read -r id need where name text; do
  [[ -n "$id" && "$id" != \#* ]] || continue
  components+=("$id")
  requires[$id]="${need#-}"
  group[$id]="$where"
  title[$id]="$name"
  description[$id]="$text"
done < "$here/components.tsv"
csharp_files=('Microsoft.CodeAnalysis.*' 'Microsoft.Build.*' Microsoft.NET.StringTools.dll 'Mono.Cecil.*' Humanizer.dll 'BuildHost-*')
fsharp_files=('FSharp.*')
suggest_files=(Anthropic.dll Microsoft.Extensions.AI.Abstractions.dll)

# The files that a part has besides its marker, as patterns in the program's folder.
files_of() {
  case "$1" in
    csharp) echo "${csharp_files[*]}" ;;
    fsharp) echo "${fsharp_files[*]}" ;;
    tool-suggest-tests) echo "${suggest_files[*]}" ;;
    js | rust | go | python) echo "$1" ;;
  esac
}

# The parts of a language's test runners and frameworks: dotnet-* for csharp, js-* for js.
parts_of() {
  local prefix="$1-" id
  [[ "$1" == csharp ]] && prefix=dotnet-
  for id in "${components[@]}"; do
    [[ "$id" != "$prefix"* ]] || echo "$id"
  done
}

# move_files <from> <to> <pattern>...
move_files() {
  local from="$1" to="$2" pattern
  shift 2
  for pattern in "$@"; do
    find "$from" -mindepth 1 -maxdepth 1 -name "$pattern" -exec mv -t "$to" {} +
  done
}

# Publishes the CLI for a platform and splits it: <stage>/<rid>/parts/<component>/ holds each part's files at their
# final relative path, so installing parts is copying their folders over each other.
stage_cli() {
  local rid="$1" parts="$stage/$1/parts" part
  local app="$parts/core"
  mkdir -p "$app"
  dotnet publish "$root/src/Mutate.App/Mutate.App.csproj" -r "$rid" -c Release -o "$app" -v quiet \
    -p:PublishSingleFile=false -p:MutateNativeRoot="$native"
  find "$app" -maxdepth 1 -name '*.xml' -delete
  for part in "${components[@]}"; do
    mkdir -p "$parts/$part/components"
    : > "$parts/$part/components/$part"
  done
  move_files "$app" "$parts/csharp" "${csharp_files[@]}"
  move_files "$app" "$parts/fsharp" "${fsharp_files[@]}"
  move_files "$app" "$parts/tool-suggest-tests" "${suggest_files[@]}"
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

# The NSIS symbol of a component's section.
symbol() { echo "Sec_${1//-/_}"; }

# The Windows installer's component tree, its descriptions, and the lists its functions go through.
windows_components() {
  local target="$1" id open="" level part
  local -a now=() next=()
  mkdir -p "$target"
  {
    for id in "${components[@]}"; do
      IFS=/ read -ra next <<< "${group[$id]}"
      level=0
      while [[ $level -lt ${#now[@]} && $level -lt ${#next[@]} && "${now[$level]}" == "${next[$level]}" ]]; do level=$((level + 1)); done
      for ((part = ${#now[@]}; part > level; part--)); do echo "SectionGroupEnd"; done
      for ((part = level; part < ${#next[@]}; part++)); do
        open=""
        # Only the languages start open: every line then fits without scrolling.
        [[ "${next[$part]}" == Languages ]] && open=" /e"
        echo "SectionGroup$open \"${next[$part]}\""
        [[ "${next[$part]}" != Reporters ]] || echo "!insertmacro JsonSection"
      done
      now=("${next[@]}")
      echo "!insertmacro ComponentSection $id \"${title[$id]}\" $(symbol "$id")"
    done
    echo "!insertmacro DashboardSection"
    for part in "${now[@]}"; do echo "SectionGroupEnd"; done
  } > "$target/sections.nsh"
  for id in "${components[@]}"; do
    echo "!insertmacro MUI_DESCRIPTION_TEXT \${$(symbol "$id")} \"${description[$id]}\""
  done > "$target/descriptions.nsh"
  for id in "${components[@]}"; do
    case "$id" in
      dotnet-* | js-* | reporter-* | tool-*)
        # The parts that are chosen together: dotnet-runner-mtp is in dotnet-runner-, tool-ts-checker in tool-. A
        # JavaScript project has a runner or a framework, not one of each, so js- is one group.
        part="$(sed -E 's/^(dotnet-[a-z]+-|js-|reporter-|tool-).*/\1/' <<< "$id")"
        echo "!insertmacro \${ACTION}Part $id \${$(symbol "$id")} $part $([[ -n "${requires[$id]}" ]] && echo "\${$(symbol "${requires[$id]}")}" || echo -1)" ;;
      *) echo "!insertmacro \${ACTION}Language $id \${$(symbol "$id")} $([[ -n "${requires[$id]}" ]] && echo "\${$(symbol "${requires[$id]}")}" || echo -1)" ;;
    esac
  done > "$target/each.nsh"
  echo "!define COMPONENT_NAMES \",all,reporter-json,$(IFS=,; echo "${components[*]}"),\"" > "$target/names.nsh"
}

windows_installers() {
  local rid="$1" part
  write_hint "$stage/$rid/parts/core" "Add it: run the mutate.net installer again and tick it, or pass it /COMPONENTS=all."
  for part in core "${components[@]}"; do
    uninstall_commands "$stage/$rid/parts/$part"
  done > "$stage/$rid/parts/uninstall.nsh"
  uninstall_commands "$stage/$rid/dashboard" > "$stage/$rid/dashboard-uninstall.nsh"
  windows_components "$stage/$rid/nsis"
  makensis -V2 -INPUTCHARSET UTF8 "-DVERSION=$version" "-DFILE_VERSION=$numbers" "-DLISTS=$stage/$rid/nsis" "-DPARTS=$stage/$rid/parts" \
    "-DOUTPUT=$out/mutate-net-$version-$rid-setup.exe" "$here/windows/mutate-net.nsi"
  makensis -V2 -INPUTCHARSET UTF8 "-DVERSION=$version" "-DFILE_VERSION=$numbers" "-DFILES=$stage/$rid/dashboard" \
    "-DOUTPUT=$out/mutate-dashboard-$version-$rid-setup.exe" "$here/windows/mutate-dashboard.nsi"
}

# deb <package> <architecture> <folder> <depends> <summary> [extra control line]
deb() {
  local package="$1" architecture="$2" folder="$3" target="$out/deb"
  # The parts of the CLI are for an apt repository, which picks the ones that belong together; the dashboard is whole.
  [[ "$package" != mutate-dashboard ]] || target="$out"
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

# "a b" -> "mutate-net-a (= version), mutate-net-b (= version)"
deb_names() {
  local id list=""
  for id in "$@"; do list+="${list:+, }mutate-net-$id (= $deb_version)"; done
  echo "$list"
}

# apt has no component tree, so every part is a package, named after its place in the tree. The packages recommend
# their parts instead of depending on them: apt installs them unless told not to, and any of them can be removed.
debian_packages() {
  local rid="$1" architecture=amd64 part folder extra debs="$stage/$1/deb" package_architecture
  local libraries="libc6 (>= 2.27), libgcc-s1 | libgcc1, libstdc++6, ca-certificates"
  local -a common=()
  [[ "$rid" == linux-arm64 ]] && architecture=arm64
  for part in "${components[@]}"; do
    [[ "$part" != reporter-* && "$part" != tool-suggest-tests ]] || common+=("$part")
  done

  folder="$debs/core"
  assemble "$rid" "$folder/usr/lib/mutate-net" core
  write_hint "$folder/usr/lib/mutate-net" "Add it: sudo apt install mutate-net-{0}"
  mkdir -p "$folder/usr/bin"
  ln -s ../lib/mutate-net/mutate "$folder/usr/bin/mutate"
  deb mutate-net-core "$architecture" "$folder" "$libraries" "polyglot mutation testing tool, without any language" \
    "Recommends: git, $(deb_names "${common[@]}")"

  for part in "${components[@]}"; do
    folder="$debs/$part"
    assemble "$rid" "$folder/usr/lib/mutate-net" "$part"
    extra=""
    case "$part" in
      csharp) extra="Recommends: $(deb_names $(parts_of csharp))" ;;
      js) extra="Recommends: $(deb_names $(parts_of js) tool-ts-checker)" ;;
    esac
    # A part that is only a marker is the same everywhere.
    package_architecture="$architecture"
    [[ "$(find "$folder" -type f | wc -l)" -gt 1 ]] || package_architecture=all
    deb "mutate-net-$part" "$package_architecture" "$folder" "$(deb_names "${requires[$part]:-core}")" \
      "mutation testing: ${group[$part]##*/}: ${title[$part]}" "$extra"
  done
  deb mutate-net "$architecture" "$debs/all" "$(deb_names core)" "polyglot mutation testing tool, with every language" \
    "Recommends: $(deb_names "${components[@]}")"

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
  local rid="$1" os cpu libc="" folder="$stage/$1/npm" id
  local -a common=()
  for id in "${components[@]}"; do
    [[ "$id" != reporter-* && "$id" != tool-* ]] || common+=("$id")
  done
  case "$rid" in
    win-x64) os=win32 cpu='"x64", "arm64"' ;; # Windows on Arm runs x64 programs
    linux-x64) os=linux cpu='"x64"' libc=$'\n  "libc": ["glibc"],' ;;
    linux-arm64) os=linux cpu='"arm64"' libc=$'\n  "libc": ["glibc"],' ;;
    osx-x64) os=darwin cpu='"x64"' ;;
    osx-arm64) os=darwin cpu='"arm64"' ;;
  esac
  assemble "$rid" "$folder/app" core js $(parts_of js) "${common[@]}"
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

# The Homebrew options and the parts they leave out, as Ruby, aligned the way "brew style" wants it.
homebrew_components() {
  local id
  case "$1" in
    options)
      for id in "${components[@]}"; do echo "  option \"without-$id\", \"Leave out $(sed -e "s|^Languages/||" -e "s|/|, |g" <<< "${group[$id]}"): ${title[$id]}\""; done ;;
    parts)
      for id in "${components[@]}"; do
        printf '    %-32s=> %s,\n' "\"$id\"" "$([[ -n "${requires[$id]}" ]] && echo "\"${requires[$id]}\"" || echo nil)"
      done ;;
  esac
}

# install.sh, which picks the parts out of the archives: what it has to know about each.
install_script() {
  local id
  sed -e "s|@VERSION@|$version|g" -e "s|@URL@|$release_url|g" \
    -e '/^@COMPONENTS@$/{r '<(for id in "${components[@]}"; do echo "$id|${requires[$id]:--}"; done) -e 'd}' \
    -e '/^@FILES@$/{r '<(for id in "${components[@]}"; do [[ -z "$(files_of "$id")" ]] || echo "    $id) echo '$(files_of "$id")' ;;"; done) -e 'd}' \
    "$here/unix/install.sh" > "$out/install.sh"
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

mkdir -p "$out/npm" "$out/deb"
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
install_script
manifests
(cd "$out" && find . -maxdepth 1 -type f ! -name SHA256SUMS -printf '%f\n' | sort | xargs sha256sum > SHA256SUMS)
echo "Packages are in $out"
