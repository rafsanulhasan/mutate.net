<#
.SYNOPSIS
Installs the mutate.net dashboard @VERSION@ on Windows, Linux or macOS for the current user: no administrator, no root.

.DESCRIPTION
The dashboard then runs in the background while you are signed in, at http://localhost:5080. On Windows the script
downloads the dashboard's installer of this version, checks it and runs it silently; on Linux and macOS it does the same
with install.sh. Run it again to upgrade.

  irm @URL@/install-dashboard.ps1 | iex

.PARAMETER NoPath
Do not add the dashboard to your PATH.

.PARAMETER From
Take the files of the release from this folder or URL.

.PARAMETER Uninstall
Remove the dashboard. Its reports and settings stay.
#>
[CmdletBinding()]
param([switch] $NoPath, [string] $From, [switch] $Uninstall)

@COMMON@
try {
    if (-not $onWindows) {
        $options = @('--dashboard')
        if ($NoPath) { $options += '--no-path' }
        if ($Uninstall) { $options += '--uninstall' }
        Invoke-InstallScript $options
        return
    }

    if ($Uninstall) {
        Uninstall-Setup 'mutate-dashboard'
        Write-Host 'The dashboard is removed.'
        return
    }

    $options = @('/S', '/CURRENTUSER')
    if ($NoPath) { $options += '/NOPATH' }
    Assert-NoMsi 'mutate-dashboard' 'The dashboard'
    Write-Host "Getting the mutate.net dashboard $version"
    Invoke-Setup (Get-ReleaseFile "mutate-dashboard-$version-win-x64-setup.exe" $work) $options
    Write-Host "The dashboard $version is at http://localhost:5080. Its upload key is in $env:LOCALAPPDATA\mutate-dashboard\first-install.txt: store it somewhere safe and delete the file."
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
