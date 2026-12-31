<#
.SYNOPSIS
Installs mutate.net @VERSION@ on Windows, Linux or macOS for the current user: no administrator, no root.

.DESCRIPTION
On Windows it downloads the installer of this version, checks it and runs it silently; on Linux and macOS it does the
same with install.sh. Run it again to upgrade or to change the parts.

  irm @URL@/install.ps1 | iex
  & ([scriptblock]::Create((irm @URL@/install.ps1))) -Components csharp,js -WithDashboard

.PARAMETER Components
Only these parts, for example csharp,js or all,-rust. Without it an upgrade keeps the parts you have, and a first install
takes them all. https://github.com/rafsanulhasan/mutate.net/blob/main/docs/installation.md#choosing-the-parts has the names.

.PARAMETER WithDashboard
Install the dashboard too. install-dashboard.ps1 installs only the dashboard.

.PARAMETER NoPath
Do not add mutate.net to your PATH.

.PARAMETER From
Take the files of the release from this folder or URL.

.PARAMETER Uninstall
Remove mutate.net, and with -WithDashboard the dashboard too. Its reports and settings stay.
#>
[CmdletBinding()]
param([string[]] $Components, [switch] $WithDashboard, [switch] $NoPath, [string] $From, [switch] $Uninstall)

@COMMON@
try {
    if (-not $onWindows) {
        $options = @()
        if ($Components) { $options += '--components', ($Components -join ',') }
        if ($WithDashboard) { $options += '--with-dashboard' }
        if ($NoPath) { $options += '--no-path' }
        if ($Uninstall) { $options += '--uninstall' }
        Invoke-InstallScript $options
        return
    }

    if ($Uninstall) {
        Uninstall-Setup 'mutate.net'
        if ($WithDashboard) { Uninstall-Setup 'mutate-dashboard' }
        Write-Host 'mutate.net is removed.'
        return
    }

    $options = @('/S')
    if ($Components) { $options += "/COMPONENTS=$($Components -join ',')" }
    if ($WithDashboard) { $options += '/DASHBOARD' }
    if ($NoPath) { $options += '/NOPATH' }
    Assert-NoMsi 'mutate.net' 'mutate.net'
    Write-Host "Getting mutate.net $version"
    Invoke-Setup (Get-ReleaseFile "mutate-net-$version-win-x64-setup.exe" $work) $options
    $folder = (Get-ItemProperty 'HKCU:\Software\mutate.net').InstallDir
    Write-Host "mutate.net $version is installed in ${folder}: open a new terminal and run 'mutate' in a project."
    if ($WithDashboard) { Write-Host "The dashboard is at http://localhost:5080. Its upload key is in $env:LOCALAPPDATA\mutate-dashboard\first-install.txt: store it somewhere safe and delete the file." }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
