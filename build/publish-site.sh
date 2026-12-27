#!/usr/bin/env bash
# Builds the website (src/Mutate.Site) and puts it on the branch gh-pages, which GitHub Pages serves: docs/publishing-site.md.
#
#   build/publish-site.sh [--push] [remote]     (default remote: origin)
#
# Without --push it only builds the site and says what a push would change. The branch keeps its history, and nothing in
# the working tree changes. Needs: the .NET 11 SDK and git.
set -euo pipefail

push=false
if [[ "${1:-}" == --push ]]; then
  push=true
  shift
fi
remote="${1:-origin}"
if [[ $# -gt 1 || "$remote" == -* ]]; then
  echo "Usage: build/publish-site.sh [--push] [remote]" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$root"
if [[ -n "$(git status --porcelain)" ]]; then
  echo "The working tree has changes that are not committed. The site is published from a commit." >&2
  exit 1
fi

site="$root/artifacts/site"
dotnet run --project src/Mutate.Site -c Release -- "$site"

heads="$(git ls-remote --heads "$remote" refs/heads/gh-pages)"
parent="${heads%%[[:space:]]*}"
[[ -z "$parent" ]] || git fetch --quiet --depth 1 "$remote" "$parent"

# An index of its own: the files of the site become a commit without a checkout.
index="$(mktemp -d)"
trap 'rm -rf "$index"' EXIT
export GIT_INDEX_FILE="$index/index"
git --work-tree="$site" -c core.autocrlf=false -c core.safecrlf=false add --all --force "$site"
tree="$(git write-tree)"

if [[ -n "$parent" ]]; then
  if [[ "$tree" == "$(git rev-parse "$parent^{tree}")" ]]; then
    echo "The published site is already the same."
    exit 0
  fi
  git diff-tree -r --shortstat "$parent" "$tree"
else
  echo "$remote has no branch gh-pages yet: a push creates it."
fi

if [[ "$push" == false ]]; then
  echo "Nothing was pushed. Look at $site, then run this again with --push."
  exit 0
fi

commit="$(git commit-tree "$tree" ${parent:+-p "$parent"} -m "Publish the website from $(git rev-parse HEAD)")"
git push "$remote" "$commit:refs/heads/gh-pages"
