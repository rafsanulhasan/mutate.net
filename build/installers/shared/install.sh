#!/bin/sh
# Installs mutate.net @VERSION@ on Linux and macOS for the current user, in the home folder: no root, no sudo.
# Run it again to upgrade or to change the parts. build/installers/build.sh fills in the version and the parts.
set -eu

version='@VERSION@'
url='@URL@'

usage() {
  cat <<USAGE
Installs mutate.net $version for the current user, without root.

  curl -fsSL $url/install.sh | sh
  curl -fsSL $url/install.sh | sh -s -- [options]

  --components <names>  Only these parts, for example csharp,js or all,-rust. A group that is not named (reporters, for
                        example) is installed whole, and a minus leaves one part out. Without it an upgrade keeps the
                        parts you have, and a first install takes them all.
  --add <names>         Add parts to the ones you have.
  --remove <names>      Take parts away from them.
  --list                Show the names of the parts.
  --with-dashboard      Install the dashboard too, and run it in the background as you. See --dashboard.
  --dashboard           Install only the dashboard, and run it in the background as you.
  --prefix <folder>     Install below this folder (default: ~/.local): the command goes in bin, the program in lib.
  --no-path             Do not add the bin folder to the PATH in your shell's start-up file.
  --from <folder>       Take the archives and SHA256SUMS from this folder or URL.
  --uninstall           Remove mutate.net, or with --dashboard the dashboard. Its reports and settings stay.

The names are in https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md#choosing-the-parts
USAGE
}

# Every part and the part it needs, or "-". A part is listed after the one it needs.
parts() {
  cat <<'PARTS'
@COMPONENTS@
PARTS
}

# The files of the parts that have some of their own, as patterns in the program's folder. The other parts only have
# their marker in the components folder.
files_of() {
  case "$1" in
@FILES@
  esac
}

fail() {
  echo "mutate.net: $1" >&2
  exit "${2:-1}"
}

has() { command -v "$1" >/dev/null 2>&1; }

# Prints the parts to install: choose <all, or the installed parts> <--components> <--add> <--remove>. --components
# follows the rules of the Windows installer's /COMPONENTS.
choose() {
  parts | awk -v have="$1" -v only="$2" -v add="$3" -v remove="$4" '
    # The parts that are chosen together. A JavaScript project has a runner or a framework, not one of each.
    function group(id) {
      if (id ~ /^dotnet-runner-/) return "dotnet-runner"
      if (id ~ /^dotnet-framework-/) return "dotnet-framework"
      if (id ~ /^js-/) return "js-"
      if (id ~ /^reporter-/) return "reporter"
      if (id ~ /^tool-/) return "tool"
      return "language"
    }
    function check(name) {
      if (name == "all" || name == "reporter-json" || name in needs) return
      print "mutate.net: there is no part \"" name "\"; --list shows them." > "/dev/stderr"
      exit 2
    }
    # Adds a part, what it needs, and its runners, frameworks and tools, except those of a group that is named.
    function include(id, i) {
      on[id] = 1
      for (i = 1; i <= count; i++)
        if (needs[ids[i]] == id && group(ids[i]) != "language" && !(group(ids[i]) in named)) on[ids[i]] = 1
      if (needs[id] != "-" && !(needs[id] in on)) include(needs[id])
    }
    { split($0, column, "|"); ids[++count] = column[1]; needs[column[1]] = column[2] }
    END {
      onlyCount = split(only, onlyNames, ",")
      addCount = split(add, addNames, ",")
      removeCount = split(remove, removeNames, ",")
      for (i = 1; i <= onlyCount; i++) {
        name = onlyNames[i]
        minus = sub(/^-/, "", name)
        check(name)
        if (minus) { removeNames[++removeCount] = name; onlyNames[i] = "" }
        else if (name == "all") all = 1
        else named[group(name)] = 1
      }
      for (i = 1; i <= addCount; i++) {
        check(addNames[i])
        if (addNames[i] == "all") all = 1
        else named[group(addNames[i])] = 1
      }

      # A runner or a framework stands for its language.
      language = ("language" in named) || ("dotnet-runner" in named) || ("dotnet-framework" in named) || ("js-" in named)
      if (only == "") {
        n = split(have, haveNames, ",")
        for (i = 1; i <= n; i++) if (haveNames[i] in needs) on[haveNames[i]] = 1
      }
      for (i = 1; i <= count; i++) {
        kind = group(ids[i])
        if (all || (only == "" && have == "all")) on[ids[i]] = 1
        else if (only != "" && kind == "language" && !language) include(ids[i])
        else if (only != "" && (kind == "reporter" || kind == "tool") && !(kind in named)) on[ids[i]] = 1
      }
      for (i = 1; i <= onlyCount; i++) if (onlyNames[i] in needs) include(onlyNames[i])
      for (i = 1; i <= addCount; i++) if (addNames[i] in needs) include(addNames[i])
      for (i = 1; i <= removeCount; i++) { check(removeNames[i]); delete on[removeNames[i]] }

      for (i = 1; i <= count; i++) {
        if (ids[i] in on && needs[ids[i]] != "-" && !(needs[ids[i]] in on)) delete on[ids[i]]
        if (ids[i] in on) print ids[i]
      }
    }'
}

platform() {
  os="$(uname -s)"
  cpu="$(uname -m)"
  case "$os" in
    Linux)
      if ls /lib/ld-musl-* >/dev/null 2>&1 && ! getconf GNU_LIBC_VERSION >/dev/null 2>&1; then
        fail "this Linux uses musl, and mutate.net's programs need glibc. Use the .NET tool: dotnet tool install --global dotnet-mutate --prerelease"
      fi
      os=linux ;;
    Darwin)
      os=osx
      # A shell that runs through Rosetta says x86_64 on Apple silicon.
      [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" != 1 ] || cpu=arm64 ;;
    *) fail "there is no program for $os; see https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md" ;;
  esac
  case "$cpu" in
    x86_64 | amd64) echo "$os-x64" ;;
    aarch64 | arm64) echo "$os-arm64" ;;
    *) fail "there is no program for $cpu processors" ;;
  esac
}

# fetch <file name> <target>
fetch() {
  case "$source" in
    http://* | https://*)
      if has curl; then
        curl -fsSL --retry 3 -o "$2" "$source/$1" || fail "could not download $source/$1"
      elif has wget; then
        wget -q -O "$2" "$source/$1" || fail "could not download $source/$1"
      else
        fail "curl or wget is needed"
      fi ;;
    *) cp "$source/$1" "$2" || fail "$source/$1 is missing" ;;
  esac
}

checksum() {
  if has sha256sum; then sha256sum "$1"; else shasum -a 256 "$1"; fi | cut -d' ' -f1
}

# Downloads an archive, checks it and extracts it to $work/<name>.
unpack() {
  echo "Getting $1"
  fetch SHA256SUMS "$work/SHA256SUMS"
  fetch "$1.tar.gz" "$work/archive"
  expected="$(awk -v name="$1.tar.gz" '$2 == name || $2 == "*" name { print $1 }' "$work/SHA256SUMS")"
  [ -n "$expected" ] || fail "SHA256SUMS does not list $1.tar.gz"
  [ "$(checksum "$work/archive")" = "$expected" ] || fail "$1.tar.gz does not match its checksum: nothing was changed"
  tar -xzf "$work/archive" -C "$work"
}

# Puts a folder in the place of the installed one. The old one goes with the working folder.
replace() {
  mkdir -p "$(dirname "$app")"
  [ ! -e "$app" ] || mv "$app" "$work/old"
  mv "$1" "$app"
}

# The start-up file of the user's shell.
profile() {
  case "${SHELL:-}" in
    */zsh) echo "${ZDOTDIR:-$HOME}/.zshrc" ;;
    */bash) if [ "$(uname -s)" = Darwin ]; then echo "$HOME/.bash_profile"; else echo "$HOME/.bashrc"; fi ;;
    */fish) echo "${XDG_CONFIG_HOME:-$HOME/.config}/fish/conf.d/mutate-net.fish" ;;
    *) echo "$HOME/.profile" ;;
  esac
}

mark='# added by the mutate.net installer'

add_to_path() {
  case ":$PATH:" in *":$bin:"*) return ;; esac
  if [ "$change_path" = 0 ]; then
    echo "$bin is not on your PATH."
    return
  fi
  file="$(profile)"
  if ! grep -qsF "$mark" "$file"; then
    mkdir -p "$(dirname "$file")"
    # $PATH is for that file to expand.
    # shellcheck disable=SC2016
    case "$file" in
      *.fish) printf 'fish_add_path "%s" %s\n' "$bin" "$mark" >> "$file" ;;
      *) printf 'export PATH="%s:$PATH" %s\n' "$bin" "$mark" >> "$file" ;;
    esac
    echo "Added $bin to the PATH in $file."
  fi
  echo "Open a new terminal, or run: export PATH=\"$bin:\$PATH\""
}

# Once neither program is left.
remove_from_path() {
  [ ! -L "$bin/mutate" ] && [ ! -L "$bin/mutate-dashboard" ] || return 0
  file="$(profile)"
  grep -qsF "$mark" "$file" || return 0
  # Written back into the file, which can be a link into a dotfiles repository.
  grep -vF "$mark" "$file" > "$work/profile" || true
  cat "$work/profile" > "$file"
  echo "Removed $bin from the PATH in $file."
}

link() {
  mkdir -p "$bin"
  ln -sf "$app/$program" "$bin/$program"
}

install_cli() {
  have=all
  # The names are the installer's own.
  # shellcheck disable=SC2012
  if [ -f "$app/components/core" ]; then have="$(ls "$app/components" | tr '\n' ',')"; fi
  chosen="$(choose "$have" "$only" "$add" "$remove")" || exit 2
  name="mutate-net-$version-$(platform)"
  unpack "$name"
  # The patterns are for find, not for the shell.
  set -f
  for part in $(parts | cut -d'|' -f1); do
    if echo "$chosen" | grep -qx "$part"; then continue; fi
    rm -f "${work:?}/${name:?}/components/${part:?}"
    for pattern in $(files_of "$part"); do
      find "${work:?}/${name:?}" -mindepth 1 -maxdepth 1 -name "$pattern" -exec rm -rf {} +
    done
  done
  set +f
  echo "Add it: curl -fsSL $url/install.sh | sh -s -- --add {0}" > "$work/$name/components/core"
  replace "$work/$name"
  link
  echo "mutate.net $version is installed in $app: run 'mutate' in a project."
}

install_dashboard() {
  name="mutate-dashboard-$version-$(platform)"
  unpack "$name"
  if [ -x "$app/mutate-dashboard" ]; then "$app/mutate-dashboard" service stop --user >/dev/null 2>&1 || true; fi
  replace "$work/$name"
  start_dashboard
}

# start_dashboard [options of service install]
start_dashboard() {
  link
  echo "The mutate.net dashboard $version is installed in $app."
  status=0
  "$app/mutate-dashboard" service install --user "$@" || status=$?
  # 5: there is no service manager, as in a container. The program says so.
  [ "$status" = 0 ] || [ "$status" = 5 ] ||
    fail "the dashboard does not run in the background yet; to try again: $bin/mutate-dashboard service install --user" "$status"
}

uninstall() {
  [ -d "$app" ] || fail "there is no $app"
  if [ "$program" = mutate-dashboard ]; then
    "$app/mutate-dashboard" service uninstall --user || fail "the dashboard could not be stopped, so nothing was removed"
  fi
  mv "$app" "$work/old"
  if [ -L "$bin/$program" ]; then rm -f "${bin:?}/${program:?}"; fi
  echo "Removed $app."
  remove_from_path
}

# The macOS package (shared/pkg.mjs) puts the program in place and leaves the rest to this script.
finish_package() {
  if [ "$program" = mutate-dashboard ]; then
    start_dashboard --key-file "$HOME/Library/Application Support/mutate-dashboard/first-install.txt"
  else
    link
  fi
}

choose_dashboard() {
  program=mutate-dashboard
  app="$prefix/lib/mutate-dashboard"
}

main() {
  only='' add='' remove='' change_path=1 action=install program=mutate with_dashboard=0 source="$url"
  prefix="${HOME:?}/.local"
  while [ $# -gt 0 ]; do
    case "$1" in
      --components | --add | --remove | --prefix | --from)
        [ -n "${2:-}" ] || fail "$1 needs a value" 2
        case "$1" in
          --components) only="$2" ;;
          --add) add="$2" ;;
          --remove) remove="$2" ;;
          --prefix) prefix="$2" ;;
          --from) source="$2" ;;
        esac
        shift ;;
      --dashboard) program=mutate-dashboard ;;
      --with-dashboard) with_dashboard=1 ;;
      --finish-package) action=finish ;;
      --no-path) change_path=0 ;;
      --uninstall) action=uninstall ;;
      --list) parts | cut -d'|' -f1; exit 0 ;;
      -h | --help) usage; exit 0 ;;
      *) usage >&2; exit 2 ;;
    esac
    shift
  done
  mkdir -p "$prefix"
  prefix="$(cd "$prefix" && pwd)"
  bin="$prefix/bin"
  app="$prefix/lib/mutate-net"
  if [ "$program" = mutate-dashboard ]; then
    [ -z "$only$add$remove" ] || fail "the dashboard has no parts to choose" 2
    choose_dashboard
  fi

  # Next to the target, so that putting the new version in place is a rename.
  work="$(mktemp -d "$prefix/.mutate-net.XXXXXX")"
  trap 'rm -rf "${work:?}"' EXIT
  trap 'exit 1' INT TERM HUP

  if [ "$action" = uninstall ]; then
    uninstall
    if [ "$with_dashboard" = 1 ] && [ "$program" = mutate ]; then
      choose_dashboard
      uninstall
    fi
    exit 0
  fi
  if [ "$action" = finish ]; then
    finish_package
  elif [ "$program" = mutate-dashboard ]; then
    install_dashboard
  else
    install_cli
  fi
  add_to_path
  if [ "$with_dashboard" = 1 ] && [ "$program" = mutate ]; then
    choose_dashboard
    install_dashboard
  fi
}

# At the end, so that a download that was cut off runs nothing.
main "$@"
