#!/usr/bin/env bash
# Lays the .deb packages out as an apt repository: static files that any web server or GitHub Pages can serve.
#
#   build/installers/shared/apt-repository.sh <installers-folder> <repository-folder> [gpg-key-id]
#
# Packages already in the repository folder stay, so older versions remain installable. With a key id, the repository
# is signed with that key from your gpg keyring and its public half is written to mutate-net.gpg; without one it is
# unsigned, for tests only ([trusted=yes]). Needs apt-ftparchive (apt-utils) and gpg.
set -euo pipefail

debs="$(cd "$1" && pwd)"
mkdir -p "$2/pool"
repository="$(cd "$2" && pwd)"
key="${3:-}"

# mutate-net-standalone is one file for a download page: in a repository its parts are packages.
find "$debs" -maxdepth 2 -name '*.deb' ! -name 'mutate-net-standalone_*' -exec cp -t "$repository/pool" {} +
cd "$repository"
for architecture in amd64 arm64; do
  folder="dists/stable/main/binary-$architecture"
  mkdir -p "$folder"
  apt-ftparchive --arch "$architecture" packages pool > "$folder/Packages"
  gzip -9nkf "$folder/Packages"
done
rm -f dists/stable/Release dists/stable/Release.gpg dists/stable/InRelease
apt-ftparchive \
  -o APT::FTPArchive::Release::Origin=mutate.net \
  -o APT::FTPArchive::Release::Label=mutate.net \
  -o APT::FTPArchive::Release::Suite=stable \
  -o APT::FTPArchive::Release::Codename=stable \
  -o APT::FTPArchive::Release::Components=main \
  -o APT::FTPArchive::Release::Architectures="amd64 arm64" \
  release dists/stable > "$repository/Release.new"
mv "$repository/Release.new" dists/stable/Release
if [[ -n "$key" ]]; then
  gpg --batch --yes --local-user "$key" --clearsign --output dists/stable/InRelease dists/stable/Release
  gpg --batch --yes --local-user "$key" --armor --detach-sign --output dists/stable/Release.gpg dists/stable/Release
  gpg --batch --yes --output mutate-net.gpg --export "$key"
fi
echo "The apt repository is in $repository"
