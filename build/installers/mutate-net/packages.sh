# shellcheck shell=bash disable=SC2154 # build.sh, which sources this file, sets the variables
# The packages of the CLI, mutate.net. Its parts are in components.tsv.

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
done < "$here/mutate-net/components.tsv"
csharp_files=('Microsoft.CodeAnalysis.*' 'Microsoft.Build.*' Microsoft.NET.StringTools.dll 'Mono.Cecil.*' Humanizer.dll 'BuildHost-*')
fsharp_files=('FSharp.*')
suggest_files=(Anthropic.dll Microsoft.Extensions.AI.Abstractions.dll)

# The files that a part has besides its marker, as patterns in the program's folder.
files_of() {
  case "$1" in
    csharp) echo "${csharp_files[*]}" ;;
    fsharp) echo "${fsharp_files[*]}" ;;
    tool-suggest-tests) echo "${suggest_files[*]}" ;;
    js | rust | go | python | wasm | native | llvm) echo "$1" ;;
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
  # One engine for Java, C, C++ and PHP: it stays with the program.
  mkdir -p "$app/tree/native"
  cp -r "$native/tree/native/$rid" "$app/tree/native/"
  mv "$app/js" "$parts/js/js"
  for part in js rust go python wasm native llvm; do
    mkdir -p "$parts/$part/$part/native"
    cp -r "$native/$part/native/$rid" "$parts/$part/$part/native/"
  done
  cp "$root/LICENSE" "$app/LICENSE"
  normalize_modes "$parts"
}

cli_archive() {
  local rid="$1" folder="$stage/$1/archive/mutate-net-$version-$1"
  assemble "$rid" "$folder" core "${components[@]}"
  write_hint "$folder" "Extract the archive again: it has every component."
  archive "$rid" mutate-net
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

cli_windows() {
  local rid="$1" part
  write_hint "$stage/$rid/parts/core" "Add it: run the mutate.net installer again and choose it."
  for part in core "${components[@]}"; do
    uninstall_commands "$stage/$rid/parts/$part"
  done > "$stage/$rid/parts/uninstall.nsh"
  windows_components "$stage/$rid/nsis"
  setup "$rid" mutate-net "$here/mutate-net/setup.nsi" "-DLISTS=$stage/$rid/nsis" "-DPARTS=$stage/$rid/parts" \
    "-DDASHBOARD=$out/mutate-dashboard-$version-$rid-setup.exe"
  windows_package "$rid" mutate-net
}

cli_macos() {
  write_hint "$stage/$1/parts/core" "Add it: open the mutate.net .pkg again and tick it."
  macos_package "$1" mutate-net
}

# "a b" -> "mutate-net-a (= version), mutate-net-b (= version)"
deb_names() {
  local id list=""
  for id in "$@"; do list+="${list:+, }mutate-net-$id (= $deb_version)"; done
  echo "$list"
}

# apt has no component tree, so every part is a package, named after its place in the tree. The packages recommend
# their parts instead of depending on them: apt installs them unless told not to, and any of them can be removed.
cli_debian() {
  local rid="$1" architecture=amd64 part folder extra debs="$stage/$1/deb" package_architecture script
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

  # Everything in one file, for a download page. apt cannot leave parts of a package out, so the choice is whether the
  # dashboard runs (debconf asks).
  folder="$debs/standalone"
  assemble "$rid" "$folder/usr/lib/mutate-net" core "${components[@]}"
  write_hint "$folder/usr/lib/mutate-net" "Add it: sudo apt install --reinstall the .deb file, which has every component."
  cp -a "$stage/$rid/dashboard" "$folder/usr/lib/mutate-net/dashboard"
  mkdir -p "$folder/usr/bin" "$folder/DEBIAN"
  ln -s ../lib/mutate-net/mutate "$folder/usr/bin/mutate"
  install -m 644 "$here/mutate-net/debian/templates" "$folder/DEBIAN/templates"
  for script in config postinst prerm postrm; do
    install -m 755 "$here/mutate-net/debian/$script" "$folder/DEBIAN/$script"
  done
  deb mutate-net-standalone "$architecture" "$folder" "$libraries, debconf (>= 0.5) | debconf-2.0" \
    "polyglot mutation testing tool, everything in one package" \
    $'Recommends: git\nProvides: mutate-net\nConflicts: mutate-net, mutate-net-core\nReplaces: mutate-net, mutate-net-core'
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
  cp "$here/mutate-net/npm/package.json" "$here/mutate-net/npm/README.md" "$here/mutate-net/npm/mutate-net.js" "$root/LICENSE" "$folder/"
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
