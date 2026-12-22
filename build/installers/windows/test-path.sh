#!/usr/bin/env bash
# Checks the installers' PATH editing (common.nsh) on Linux, under Wine: a PATH longer than NSIS strings must survive.
# Needs makensis and wine with wine32. Run it after a change to common.nsh:  build/installers/windows/test-path.sh
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/mutate-path-test.XXXXXX")"
export WINEPREFIX="$work/wine" WINEDEBUG=-all
trap 'wineserver -k 2>/dev/null || true; rm -rf "${work:?}"' EXIT

cat > "$work/edit.nsi" <<NSI
Unicode true
OutFile "$work/edit.exe"
RequestExecutionLevel user
SilentInstall silent
!addincludedir "$here"
!include common.nsh
!insertmacro PathFunctions ""
Section
  \${GetParameters} \$1
  \${GetOptions} \$1 "/ACTION=" \$2
  \${GetOptions} \$1 "/FOLDER=" \$3
  Push \$2
  Push user
  Push \$3
  Call EditPath
SectionEnd
NSI
makensis -V2 "$work/edit.nsi"
wineboot -i >/dev/null 2>&1

failures=0
# check <PATH before, or - for none> <add|remove> <folder> <PATH after>
check() {
  local after
  if [[ "$1" == - ]]; then
    wine reg delete 'HKCU\Environment' /v Path /f >/dev/null 2>&1 || true
  else
    wine reg add 'HKCU\Environment' /v Path /t REG_EXPAND_SZ /d "$1" /f >/dev/null 2>&1
  fi
  wine "$work/edit.exe" "/ACTION=$2" "/FOLDER=$3" 2>/dev/null
  after="$(wine reg query 'HKCU\Environment' /v Path 2>/dev/null | tr -d '\r' | sed -n 's/^ *Path *REG_EXPAND_SZ *//p')"
  if [[ "$after" == "$4" ]]; then
    echo "ok      $2 $3 (${#1} characters)"
  else
    echo "FAILED  $2 $3: '$1' became '$after', expected '$4'"
    failures=$((failures + 1))
  fi
}

long="%USERPROFILE%\\bin;C:\\$(printf 'x%.0s' $(seq 3000));C:\\last"
check "$long" add 'C:\app' "$long;C:\\app"
check "$long;C:\\app" add 'C:\APP' "$long;C:\\app"
check "$long;C:\\app" remove 'C:\app' "$long"
check 'C:\apple;C:\app;D:\C:\app2' remove 'C:\app' 'C:\apple;D:\C:\app2'
check 'C:\app;C:\z' remove 'C:\app' 'C:\z'
check 'C:\z' remove 'C:\app' 'C:\z'
check 'C:\z;' add 'C:\app' 'C:\z;C:\app'
check - add 'C:\app' 'C:\app'
exit "$((failures > 0))"
