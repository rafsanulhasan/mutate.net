# shellcheck shell=bash disable=SC2154 # build.sh, which sources this file, sets the variables
# The packages of the dashboard.

stage_dashboard() {
  local rid="$1" folder="$stage/$1/dashboard"
  dotnet publish "$root/src/Mutate.Dashboard/Mutate.Dashboard.csproj" -r "$rid" --self-contained -c Release -o "$folder" -v quiet
  find "$folder" -maxdepth 1 \( -name '*.xml' -o -name '*.pdb' \) -delete
  cp "$root/LICENSE" "$folder/LICENSE"
  normalize_modes "$folder"
}

dashboard_archive() {
  local folder="$stage/$1/archive/mutate-dashboard-$version-$1"
  mkdir -p "$folder"
  cp -a "$stage/$1/dashboard/." "$folder/"
  archive "$1" mutate-dashboard
}

# The .exe asks whether to install for the user alone or, as a Windows service, for everyone; the .msi is per user.
dashboard_windows() {
  local rid="$1"
  uninstall_commands "$stage/$rid/dashboard" > "$stage/$rid/dashboard-uninstall.nsh"
  setup "$rid" mutate-dashboard "$here/dashboard/setup.nsi" "-DFILES=$stage/$rid/dashboard"
  windows_package "$rid" mutate-dashboard
}

dashboard_macos() { macos_package "$1" mutate-dashboard; }

dashboard_debian() {
  local rid="$1" architecture=amd64 folder="$stage/$1/deb/dashboard"
  [[ "$rid" == linux-arm64 ]] && architecture=arm64
  mkdir -p "$folder/usr/lib/mutate-dashboard" "$folder/usr/bin" "$folder/DEBIAN"
  cp -a "$stage/$rid/dashboard/." "$folder/usr/lib/mutate-dashboard/"
  ln -s ../lib/mutate-dashboard/mutate-dashboard "$folder/usr/bin/mutate-dashboard"
  install -m 755 "$here/dashboard/debian/postinst" "$folder/DEBIAN/postinst"
  install -m 755 "$here/dashboard/debian/prerm" "$folder/DEBIAN/prerm"
  install -m 755 "$here/dashboard/debian/postrm" "$folder/DEBIAN/postrm"
  deb mutate-dashboard "$architecture" "$folder" "$libraries" "dashboard for mutate.net reports, as a service"
}
