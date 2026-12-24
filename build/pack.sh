#!/usr/bin/env bash
# Packs the dotnet-mutate tool with the native engines for every supported platform, and MutateNet.Testing.
#
#   build/pack.sh [output-folder]        (default: artifacts/package)
#
# Needs: the .NET 11 SDK, Node.js (npm), Go, and Rust with cargo-zigbuild and Zig
# (cargo install cargo-zigbuild; pip install ziglang). Rust targets are added with rustup as needed.
# Releases are pushed to nuget.org by .github/workflows/release.yml (Trusted Publishing), which runs this script.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
out="${1:-$root/artifacts/package}"
native="$root/artifacts/native"
rm -rf "$native"
mkdir -p "$native" "$out"

# .NET runtime identifier -> Rust target. Linux binaries link against glibc 2.17 so they run on old distributions.
declare -A rust_targets=(
  [win-x64]=x86_64-pc-windows-gnu
  [linux-x64]=x86_64-unknown-linux-gnu.2.17
  [linux-arm64]=aarch64-unknown-linux-gnu.2.17
  [osx-x64]=x86_64-apple-darwin
  [osx-arm64]=aarch64-apple-darwin
)
# .NET runtime identifier -> GOOS/GOARCH.
declare -A go_targets=(
  [win-x64]=windows/amd64
  [win-arm64]=windows/arm64
  [linux-x64]=linux/amd64
  [linux-arm64]=linux/arm64
  [osx-x64]=darwin/amd64
  [osx-arm64]=darwin/arm64
)

rustup target add $(for t in "${rust_targets[@]}"; do echo "${t%.2.17}"; done) >/dev/null

for crate in js:mutate-js-core rust:mutate-rust-core python:mutate-py-core tree:mutate-tree-core wasm:mutate-wasm-core native:mutate-native-core llvm:mutate-llvm-core; do
  language="${crate%%:*}"
  name="${crate#*:}"
  for rid in "${!rust_targets[@]}"; do
    target="${rust_targets[$rid]}"
    echo "Building $name for $rid"
    (cd "$root/rust/$name" && cargo zigbuild --release --quiet --target "$target")
    exe="$name"
    [[ "$rid" == win-* ]] && exe="$name.exe"
    mkdir -p "$native/$language/native/$rid"
    cp "$root/rust/$name/target/${target%.2.17}/release/$exe" "$native/$language/native/$rid/$exe"
  done
done

for rid in "${!go_targets[@]}"; do
  echo "Building mutate-go-core for $rid"
  exe=mutate-go-core
  [[ "$rid" == win-* ]] && exe=mutate-go-core.exe
  mkdir -p "$native/go/native/$rid"
  (cd "$root/go/mutate-go-core" && CGO_ENABLED=0 GOOS="${go_targets[$rid]%/*}" GOARCH="${go_targets[$rid]#*/}" \
    go build -trimpath -ldflags="-s -w" -o "$native/go/native/$rid/$exe" .)
done

# The Babel engine and the test runner hooks are bundled from js/ by the build when its packages are installed.
(cd "$root/js" && npm ci --silent)

dotnet pack "$root/src/Mutate.Tool/Mutate.Tool.csproj" -c Release -o "$out" -p:MutateNativeRoot="$native"
dotnet pack "$root/src/Mutate.Testing/Mutate.Testing.csproj" -c Release -o "$out"
