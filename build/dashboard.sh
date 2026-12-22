#!/usr/bin/env bash
# Packs the dashboard on its own, for a server that needs nothing else of mutate.net: one archive per platform with
# the self-contained mutate-dashboard program (no .NET needed), and SHA256SUMS.
#
#   build/dashboard.sh [output-folder] [rid...]
#                      (default: artifacts/dashboard, and win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64)
#
# Needs: the .NET 11 SDK, tar and zip. The container image is built by .github/workflows/dashboard-image.yml.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="${1:-$root/artifacts/dashboard}"
shift || true
rids=("$@")
[[ ${#rids[@]} -gt 0 ]] || rids=(win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64)
mkdir -p "$out"
out="$(cd "$out" && pwd)"
version="$("$root/build/version.sh")"
staging="$(mktemp -d)"
trap 'rm -rf "$staging"' EXIT

for rid in "${rids[@]}"; do
  name="mutate-dashboard-$version-$rid"
  echo "Packing $name"
  dotnet publish "$root/src/Mutate.Dashboard/Mutate.Dashboard.csproj" -c Release -r "$rid" --self-contained \
    -o "$staging/$name" -nologo -v quiet
  cp "$root/LICENSE" "$staging/$name/"
  if [[ "$rid" == win-* ]]; then
    rm -f "$out/$name.zip"
    (cd "$staging" && zip -qr "$out/$name.zip" "$name")
  else
    tar -C "$staging" --owner=0 --group=0 -czf "$out/$name.tar.gz" "$name"
  fi
done

(cd "$out" && sha256sum mutate-dashboard-"$version"-*.{zip,tar.gz} 2>/dev/null >SHA256SUMS || true)
