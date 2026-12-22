#!/usr/bin/env bash
# Prints the version in Directory.Build.props as NuGet shows it: 1.0.0.0 with suffix preview6 is 1.0.0-preview6.
set -euo pipefail

props="$(dirname "${BASH_SOURCE[0]}")/../Directory.Build.props"
prefix="$(sed -n 's|.*<VersionPrefix>\(.*\)</VersionPrefix>.*|\1|p' "$props")"
suffix="$(sed -n 's|.*<VersionSuffix>\(.*\)</VersionSuffix>.*|\1|p' "$props")"
[[ "$prefix" =~ ^([0-9]+\.[0-9]+\.[0-9]+)\.0$ ]] && prefix="${BASH_REMATCH[1]}"
echo "$prefix${suffix:+-$suffix}"
