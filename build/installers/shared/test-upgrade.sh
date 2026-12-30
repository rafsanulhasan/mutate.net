#!/usr/bin/env bash
# Installs a released version, upgrades it to a new one and removes it again, the ways that Linux has, and checks what is left.
#
#   build/installers/shared/test-upgrade.sh <old files> <new files> [script] [deb] [tool] [dashboard]        (default: all four)
#
# <old files> and <new files> are folders with the files of a release: install.sh, SHA256SUMS, the .tar.gz archives and the .deb for this
# platform (mutate.net and the dashboard), and for "tool" the .nupkg of the new version (the old one comes from nuget.org). "deb" needs root and installs on this machine,
# so run it in a container. Everything else happens in a home folder of its own. Needs the .NET SDK, for the C# Calculator that every version mutates.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
old="$(cd "$1" && pwd)"
new="$(cd "$2" && pwd)"
shift 2
ways=("$@")
[[ ${#ways[@]} -gt 0 ]] || ways=(script deb tool dashboard)
version_of() { basename "$(ls "$1"/mutate-net-*-linux-x64.tar.gz)" -linux-x64.tar.gz | sed 's/^mutate-net-//'; }
old_version="$(version_of "$old")"
new_version="$(version_of "$new")"
work="$(mktemp -d "${TMPDIR:-/tmp}/mutate-upgrade.XXXXXX")"
trap 'rm -rf "${work:?}"' EXIT
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}" DOTNET_CLI_HOME="$work/dotnet-home" DOTNET_NOLOGO=1
export NUGET_PACKAGES="${NUGET_PACKAGES:-$HOME/.nuget/packages}" DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

step() { echo "  $*"; }
fail() { echo "FAILED: $*" >&2; exit 1; }
# The SDK keeps its own empty lock files next to a tool.
files() { (cd "$1" && find . -mindepth 1 \( -type f -o -type l \) -not -path './.store/.locks/*' | sort); }
expect_version() {
  local shown
  shown="$("${@:2}" --version | head -1)"
  [[ "$shown" == *"$1"* ]] || fail "$2 says $shown, not $1"
  step "is $1"
}
sample() {
  rm -rf "$work/repository"
  mkdir -p "$work/repository"
  (cd "$root/samples" && git ls-files -z Calculator/csharp Directory.Build.props Directory.Packages.props | xargs -0 cp --parents -t "$work/repository")
}
# Mutates the C# Calculator, with the verdicts and settings that an earlier version left there.
mutate_sample() {
  local output="$work/output.txt"
  (cd "$work/repository/Calculator/csharp" && "$@" run --project Calculator/Calculator.csproj --test-project Calculator.UnitTests/Calculator.UnitTests.csproj --concurrency 2) > "$output" 2>&1 \
    || { tail -20 "$output"; fail "$* run ended with an error"; }
  grep -E '^(Tests|Score) ' "$output" | sed 's/^/    /'
}

for way in "${ways[@]}"; do
  echo "$way: $old_version to $new_version"
  sample
  case "$way" in
    script)
      home="$work/home"
      clean="$work/clean"
      mkdir -p "$home" "$clean"
      echo '# mine' > "$home/.bashrc"
      echo '# mine' > "$home/.profile"
      cp -a "$home" "$work/before"
      run() { local at="$1"; shift; HOME="$at" SHELL=/bin/bash sh "$@" > "$work/install.txt" 2>&1 || { cat "$work/install.txt"; fail "$*"; }; }
      mutate="$home/.local/bin/mutate"

      run "$home" "$old/install.sh" --from "$old"
      expect_version "$old_version" "$mutate"
      mutate_sample "$mutate"
      run "$home" "$new/install.sh" --from "$new"
      expect_version "$new_version" "$mutate"
      mutate_sample "$mutate"
      run "$clean" "$new/install.sh" --from "$new"
      diff <(files "$home/.local") <(files "$clean/.local") || fail "the upgrade left other files than a first install"
      step "has the files of a first install"
      run "$home" "$new/install.sh" --uninstall
      [[ -z "$(files "$home/.local" 2>/dev/null)" ]] || { files "$home/.local" | head; fail "files are left"; }
      for file in .bashrc .profile; do diff "$work/before/$file" "$home/$file" || fail "$file is not as before"; done
      step "is removed, and the start-up files are as before"

      # The parts someone chose stay chosen.
      run "$home" "$old/install.sh" --from "$old" --components csharp,js-runner-vitest
      (cd "$home/.local/lib/mutate-net/components" && ls) > "$work/parts-before"
      run "$home" "$new/install.sh" --from "$new"
      (cd "$home/.local/lib/mutate-net/components" && ls) > "$work/parts-after"
      diff "$work/parts-before" "$work/parts-after" || fail "the upgrade changed the parts"
      step "keeps $(wc -l < "$work/parts-after") chosen parts"
      run "$home" "$new/install.sh" --uninstall
      ;;
    deb)
      package=mutate-net-standalone
      ! dpkg -s "$package" > /dev/null 2>&1 || fail "$package is installed here already"
      export DEBIAN_FRONTEND=noninteractive
      quiet() { "$@" > "$work/install.txt" 2>&1 || { cat "$work/install.txt"; fail "$*"; }; }
      quiet apt-get install -y "$(ls "$old"/${package}_*_amd64.deb)"
      expect_version "$old_version" /usr/bin/mutate
      mutate_sample /usr/bin/mutate
      quiet apt-get install -y "$(ls "$new"/${package}_*_amd64.deb)"
      expect_version "$new_version" /usr/bin/mutate
      mutate_sample /usr/bin/mutate
      dpkg --verify "$package" || fail "files differ from the package's"
      quiet apt-get purge -y "$package"
      left="$(ls -d /usr/bin/mutate /usr/bin/mutate-dashboard /usr/lib/mutate-net /usr/lib/mutate-dashboard /etc/mutate-dashboard /var/lib/mutate-dashboard 2>/dev/null || true)"
      [[ -z "$left" ]] || fail "left behind: $left"
      step "is removed"
      ;;
    tool)
      tool="$work/tool"
      # Without the package cache, so that the new package cannot come from an earlier build.
      packages="$work/packages"
      NUGET_PACKAGES="$packages" dotnet tool install dotnet-mutate --version "$old_version" --tool-path "$tool" > "$work/install.txt" || fail "$(cat "$work/install.txt")"
      expect_version "$old_version" "$tool/dotnet-mutate"
      mutate_sample "$tool/dotnet-mutate"
      NUGET_PACKAGES="$packages" dotnet tool update dotnet-mutate --version "$new_version" --tool-path "$tool" --add-source "$new" > "$work/install.txt" || fail "$(cat "$work/install.txt")"
      expect_version "$new_version" "$tool/dotnet-mutate"
      mutate_sample "$tool/dotnet-mutate"
      dotnet tool uninstall dotnet-mutate --tool-path "$tool" > /dev/null
      [[ -z "$(files "$tool")" ]] || { files "$tool" | head; fail "files are left in $tool"; }
      step "is removed"
      ;;
    dashboard)
      # A report that the old one took in is still there in the new one, which takes in the next.
      port=5987 key=test-upgrade
      export Dashboard__ApiKeys="$key" Dashboard__Database="$work/data/dashboard.db"
      serve() {
        mkdir -p "$work/dashboard-$2" "$work/data"
        tar -xzf "$(ls "$1"/mutate-dashboard-*-linux-x64.tar.gz)" -C "$work/dashboard-$2" --strip-components 1
        "$work/dashboard-$2/mutate-dashboard" --urls "http://127.0.0.1:$port" > "$work/dashboard-$2.txt" 2>&1 &
        server=$!
        for _ in $(seq 60); do curl -fs --noproxy 127.0.0.1 "http://127.0.0.1:$port/health" > /dev/null && return; sleep 0.5; done
        cat "$work/dashboard-$2.txt"
        fail "the dashboard $2 does not answer"
      }
      upload() {
        local report
        report="$(find "$work/repository" -name mutate-report.json -not -path '*/obj/*' | head -1)"
        curl -fsS --noproxy 127.0.0.1 -X PUT -H "X-Api-Key: $key" -H "Content-Type: application/json" --data-binary "@$report" \
          "http://127.0.0.1:$port/api/reports/github.com/owner/repo/$1" > /dev/null || fail "the dashboard refused the report of $1"
      }
      has() {
        local path
        for path in "api/reports/github.com/owner/repo/$1" "api/history/github.com/owner/repo/$1" "report-html/github.com/owner/repo/$1"; do
          curl -fsS --noproxy 127.0.0.1 -o "$work/answer" "http://127.0.0.1:$port/$path" || fail "/$path does not answer"
          grep -qi score "$work/answer" || fail "/$path has nothing"
        done
      }
      program() { mkdir -p "$work/mutate-$2"; tar -xzf "$(ls "$1"/mutate-net-*-linux-x64.tar.gz)" -C "$work/mutate-$2" --strip-components 1; }
      program "$old" old
      mutate_sample "$work/mutate-old/mutate"
      serve "$old" old
      upload first
      has first
      kill "$server"; wait "$server" 2> /dev/null || true
      serve "$new" new
      has first
      program "$new" new
      mutate_sample "$work/mutate-new/mutate"
      upload second
      has second
      kill "$server"; wait "$server" 2> /dev/null || true
      step "keeps its reports"
      ;;
    *) fail "no such way: $way" ;;
  esac
done
echo "Installing, upgrading and removing work."
