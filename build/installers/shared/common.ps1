$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # its progress bar makes Windows PowerShell's downloads slow
$version = '@VERSION@'
if (-not $From) { $From = '@URL@' }
$onWindows = $PSVersionTable.PSEdition -ne 'Core' -or $IsWindows
if ($onWindows) { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 }

# Downloads a file of the release into a folder and checks it. Returns its path.
function Get-ReleaseFile([string] $name, [string] $folder) {
    foreach ($file in 'SHA256SUMS', $name) {
        $target = Join-Path $folder $file
        if ($From -match '^https?://') { Invoke-WebRequest -UseBasicParsing "$From/$file" -OutFile $target }
        else { Copy-Item (Join-Path $From $file) $target }
    }
    $line = Get-Content (Join-Path $folder 'SHA256SUMS') | Where-Object { ($_ -split '\s+\*?', 2)[1] -eq $name }
    if (-not $line) { throw "SHA256SUMS does not list $name." }
    if ((Get-FileHash $target -Algorithm SHA256).Hash -ne ($line -split '\s')[0]) { throw "$name does not match its checksum: nothing was changed." }
    $target
}

# Runs an installer or an uninstaller and waits for it, but not for the dashboard that it starts.
function Invoke-Setup([string] $program, [string[]] $arguments) {
    $process = Start-Process $program $arguments -PassThru
    $null = $process.Handle # without it Windows PowerShell does not keep the exit code
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "$program ended with exit code $($process.ExitCode)." }
}

# The .exe refuses to install over the .msi, and says why only in its window.
function Assert-NoMsi([string] $key, [string] $name) {
    if ((Get-ItemProperty "HKCU:\Software\$key" -ErrorAction SilentlyContinue).Msi) {
        throw "$name was installed with an .msi. Remove it in Settings > Apps first, or use the .msi to upgrade it."
    }
}

function Uninstall-Setup([string] $key) {
    $entry = Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$key" -ErrorAction SilentlyContinue
    if (-not $entry) { throw "$key is not installed for you with the .exe installer or this script." }
    # NSIS runs the uninstaller from a copy, unless it is told where the program is.
    Invoke-Setup (Join-Path $entry.InstallLocation 'uninstall.exe') '/S', "_?=$($entry.InstallLocation)"
    Remove-Item (Join-Path $entry.InstallLocation 'uninstall.exe') -ErrorAction SilentlyContinue
    if ((Test-Path $entry.InstallLocation) -and -not (Get-ChildItem $entry.InstallLocation -Force)) { Remove-Item $entry.InstallLocation }
}

# Linux and macOS: install.sh does the work.
function Invoke-InstallScript([string[]] $arguments) {
    $script = Get-ReleaseFile 'install.sh' $work
    & sh $script --from $From @arguments
    if ($LASTEXITCODE -ne 0) { throw "install.sh ended with exit code $LASTEXITCODE." }
}

$work = Join-Path ([IO.Path]::GetTempPath()) "mutate-net-$([Guid]::NewGuid().ToString('N'))"
$null = New-Item -ItemType Directory $work
