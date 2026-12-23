<#
.SYNOPSIS
  Runs the mutate.net benchmarks and writes bench/results/<date>.json. See docs/benchmarks.md for what each
  scenario measures. Needs: a Release build of the tool (dotnet build -c Release), the Rust engine
  (cargo build --release in rust/mutate-js-core), and npm ci in samples/Calculator/typescript and js. The samples in every language: run_sample_benchmarks.py.
.PARAMETER Runs
  Measured runs per scenario; one warm-up run comes first and is not counted. Medians are reported.
.PARAMETER Builds
  Also measure clean and no-op builds of the .NET solution, the Rust engine, the JS bundle and the standalone binary.
#>
param(
    [int] $Runs = 5,
    [switch] $Builds,
    [string[]] $Only = @()
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$measure = Join-Path $PSScriptRoot 'Measure-Run.ps1'
$tool = Join-Path $repo 'src/Mutate.Tool/bin/Release/net11.0/dotnet-mutate.exe'
$app = Join-Path $repo 'artifacts/mutate/mutate.exe'
$core = Join-Path $repo 'rust/mutate-js-core/target/release/mutate-js-core.exe'
$cargo = Join-Path $env:USERPROFILE '.cargo/bin/cargo.exe'
$jsEngine = Join-Path $repo 'js/src/cli.mjs'
$vitestDist = Join-Path $repo 'js/node_modules/vitest/dist'
$scratch = Join-Path ([IO.Path]::GetTempPath()) 'mutate-bench'
New-Item -ItemType Directory -Force $scratch | Out-Null

function Median([double[]] $values) {
    $sorted = $values | Sort-Object
    if ($sorted.Count -eq 0) { return $null }
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

# Phase lines of the tool's summary: "  emit   465 ms   cpu   688 ms   alloc   8.8 MB".
function Read-ToolOutput([string] $text) {
    $phases = [ordered]@{}
    foreach ($m in [regex]::Matches($text, '(?m)^  (\S(?:.*?\S)?)\s{2,}(\d+) ms(?:\s+cpu\s+(\d+) ms\s+alloc\s+([\d.]+) MB)?\s*$')) {
        $phases[$m.Groups[1].Value] = [ordered]@{
            ms = [double]$m.Groups[2].Value
            cpuMs = if ($m.Groups[3].Success) { [double]$m.Groups[3].Value } else { $null }
            allocMb = if ($m.Groups[4].Success) { [double]$m.Groups[4].Value } else { $null }
        }
    }
    $tool = [regex]::Match($text, 'peak working set ([\d.]+) MB, GC collections (\d+)/(\d+)/(\d+)')
    $mutants = [regex]::Match($text, '(?m)^Mutants\s+(\d+)')
    [ordered]@{
        phases = $phases
        toolPeakWorkingSetMb = if ($tool.Success) { [double]$tool.Groups[1].Value } else { $null }
        gc = if ($tool.Success) { "$($tool.Groups[2].Value)/$($tool.Groups[3].Value)/$($tool.Groups[4].Value)" } else { $null }
        mutants = if ($mutants.Success) { [int]$mutants.Groups[1].Value } else { $null }
    }
}

# Engine stats lines: "mutate-stats phase=analyze ms=425.8 allocated_bytes=184238173 ...", and for the Babel engine the
# V8 GC trace lines in between ("allocated=4639784"), summed per phase.
function Read-EngineOutput([string] $text) {
    $phases = [ordered]@{}
    $gcBytes = 0.0
    $total = $null
    foreach ($line in $text -split "`r?`n") {
        if ($line -match '^mutate-stats phase=(\S+)(.*)$') {
            $name = $Matches[1]
            $fields = @{}
            foreach ($f in [regex]::Matches($Matches[2], '(\w+)=([\d.]+)')) { $fields[$f.Groups[1].Value] = [double]$f.Groups[2].Value }
            if ($name -eq 'total') { $total = $fields; continue }
            $alloc = if ($fields.ContainsKey('allocated_bytes')) { $fields['allocated_bytes'] } else { $gcBytes }
            $phases[$name] = [ordered]@{ ms = $fields['ms']; cpuMs = $fields['cpu_ms']; allocMb = [math]::Round($alloc / 1MB, 1); allocations = $fields['allocations'] }
            $gcBytes = 0.0
        }
        elseif ($line -match '\ballocated=(\d+)') { $gcBytes += [double]$Matches[1] }
    }
    [ordered]@{ phases = $phases; total = $total }
}

$results = [ordered]@{
    date = (Get-Date).ToString('yyyy-MM-dd')
    machine = [ordered]@{
        cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
        cores = "$((Get-CimInstance Win32_Processor | Select-Object -First 1).NumberOfCores) cores / $((Get-CimInstance Win32_Processor | Select-Object -First 1).NumberOfLogicalProcessors) threads"
        ramGb = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)
        os = (Get-CimInstance Win32_OperatingSystem).Caption + ' ' + [Environment]::OSVersion.Version
        dotnet = (& dotnet --version)
        node = (& node --version)
        rustc = (& (Join-Path $env:USERPROFILE '.cargo/bin/rustc.exe') --version)
    }
    runs = $Runs
    scenarios = [ordered]@{}
    builds = [ordered]@{}
}

function Invoke-Scenario([string] $name, [string] $file, [string[]] $arguments, [string] $directory, [hashtable] $environment, [scriptblock] $parse, [switch] $Discard) {
    if ($Only.Count -and -not ($Only | Where-Object { $name -like $_ })) { return }
    Write-Host "== $name"
    $samples = @()
    for ($i = 0; $i -le $Runs; $i++) {
        $r = & $measure -FilePath $file -ArgumentList $arguments -WorkingDirectory $directory -Environment $environment -DiscardOutput:$Discard
        if ($r.ExitCode -ne 0 -and $r.ExitCode -ne 1) { throw "$name failed ($($r.ExitCode)):`n$($r.Output)" }
        if ($i -eq 0) { continue } # warm-up
        $samples += [pscustomobject]@{ run = $r; parsed = (& $parse $r.Output) }
        Write-Host ("   run {0}: {1:F0} ms wall, {2:F0} ms CPU, {3:F0} MB peak working set" -f $i, $r.WallMs, ($r.UserCpuMs + $r.KernelCpuMs), $r.PeakWorkingSetMb)
    }

    $phaseNames = $samples[0].parsed.phases.Keys
    $phases = [ordered]@{}
    foreach ($phase in $phaseNames) {
        $phases[$phase] = [ordered]@{}
        foreach ($field in 'ms', 'cpuMs', 'allocMb', 'allocations') {
            $values = @($samples | ForEach-Object { $_.parsed.phases[$phase][$field] } | Where-Object { $null -ne $_ })
            if ($values.Count) { $phases[$phase][$field] = Median $values }
        }
    }

    $results.scenarios[$name] = [ordered]@{
        wallMs = Median ($samples | ForEach-Object { $_.run.WallMs })
        cpuMs = Median ($samples | ForEach-Object { $_.run.UserCpuMs + $_.run.KernelCpuMs })
        userCpuMs = Median ($samples | ForEach-Object { $_.run.UserCpuMs })
        kernelCpuMs = Median ($samples | ForEach-Object { $_.run.KernelCpuMs })
        peakWorkingSetMb = Median ($samples | ForEach-Object { $_.run.PeakWorkingSetMb })
        peakCommitMb = Median ($samples | ForEach-Object { $_.run.PeakCommitMb })
        peakProcessCommitMb = Median ($samples | ForEach-Object { $_.run.PeakProcessCommitMb })
        processes = Median ($samples | ForEach-Object { $_.run.Processes })
        toolPeakWorkingSetMb = Median (@($samples | ForEach-Object { $_.parsed.toolPeakWorkingSetMb } | Where-Object { $null -ne $_ }))
        gc = $samples[-1].parsed.gc
        mutants = $samples[-1].parsed.mutants
        engineTotal = $samples[-1].parsed.total
        phases = $phases
    }
}

$toolParse = { param($text) Read-ToolOutput $text }
$engineParse = { param($text) Read-EngineOutput $text }
$noCore = @{ MUTATE_JS_CORE = 'babel'; MUTATE_JS_ENGINE = $jsEngine }
$withCore = @{ MUTATE_JS_CORE = $core; MUTATE_JS_ENGINE = $jsEngine }

if ($Builds) {
    function Invoke-Build([string] $name, [string] $file, [string[]] $arguments, [string] $directory, [scriptblock] $before) {
        Write-Host "== build $name"
        if ($before) { & $before | Out-Null }
        $r = & $measure -FilePath $file -ArgumentList $arguments -WorkingDirectory $directory
        if ($r.ExitCode -ne 0) { throw "build $name failed:`n$($r.Output)" }
        $results.builds[$name] = [ordered]@{ wallMs = $r.WallMs; cpuMs = $r.UserCpuMs + $r.KernelCpuMs; peakWorkingSetMb = $r.PeakWorkingSetMb; peakCommitMb = $r.PeakCommitMb; processes = $r.Processes }
        Write-Host ("   {0:F0} ms wall, {1:F0} ms CPU" -f $r.WallMs, ($r.UserCpuMs + $r.KernelCpuMs))
    }

    $dotnetArgs = @('build', 'mutate.net.slnx', '-c', 'Release', '-nodeReuse:false', '-p:UseSharedCompilation=false')
    Invoke-Build 'dotnet-solution-clean' 'dotnet' $dotnetArgs $repo { & dotnet clean (Join-Path $repo 'mutate.net.slnx') -c Release -v q -nodeReuse:false }
    Invoke-Build 'dotnet-solution-noop' 'dotnet' $dotnetArgs $repo $null
    $crate = Join-Path $repo 'rust/mutate-js-core'
    Invoke-Build 'rust-engine-clean' $cargo @('build', '--release') $crate { & $cargo clean --release --manifest-path (Join-Path $crate 'Cargo.toml') }
    Invoke-Build 'rust-engine-noop' $cargo @('build', '--release') $crate $null
    Invoke-Build 'js-bundle' 'cmd.exe' @('/d', '/c', 'npm run build') (Join-Path $repo 'js') $null
    Invoke-Build 'standalone-app-publish' 'dotnet' @('publish', 'src/Mutate.App', '-r', 'win-x64', '-c', 'Release', '-o', 'artifacts/mutate', '-nodeReuse:false', '-p:UseSharedCompilation=false') $repo $null
}

# C# through the .NET engine, with both front ends.
foreach ($front in @(@{ name = 'tool'; exe = $tool }, @{ name = 'app'; exe = $app })) {
    if (-not (Test-Path $front.exe)) { Write-Warning "$($front.exe) not found; skipping"; continue }
    $calculator = Join-Path $repo 'samples/Calculator/csharp/Calculator'
    Invoke-Scenario "csharp-calculator-msbuild-$($front.name)" $front.exe @('run', '--project', 'Calculator.csproj', '--no-cache', '--no-result-cache', '--output', "$scratch/cs") $calculator @{} $toolParse
    Invoke-Scenario "csharp-calculator-cached-$($front.name)" $front.exe @('run', '--project', 'Calculator.csproj', '--no-result-cache', '--output', "$scratch/cs") $calculator @{} $toolParse
    Invoke-Scenario "csharp-calculator-incremental-$($front.name)" $front.exe @('run', '--project', 'Calculator.csproj', '--output', "$scratch/cs") $calculator @{} $toolParse
    foreach ($project in 'Mutate.Core', 'Mutate.CSharp') {
        Invoke-Scenario "csharp-$($project.ToLowerInvariant())-notest-$($front.name)" $front.exe @('run', '--project', "src/$project/$project.csproj", '--no-test', '--no-result-cache', '--output', "$scratch/$project") $repo @{} $toolParse
    }
}

# JavaScript/TypeScript through the .NET engine, analysis by Babel or by the Rust engine.
$directory = Join-Path $repo 'samples/Calculator/typescript'
foreach ($sample in @('calculator')) {
    Invoke-Scenario "js-$sample-babel" $tool @('run', '--project', '.', '--no-result-cache', '--output', "$scratch/$sample-babel") $directory $noCore $toolParse
    Invoke-Scenario "js-$sample-rust" $tool @('run', '--project', '.', '--no-result-cache', '--output', "$scratch/$sample-rust") $directory $withCore $toolParse
}

# The engines alone: find, analyze and place every mutant, then serialize the result.
foreach ($corpus in @(@{ name = 'vitest-dist'; root = $vitestDist }, @{ name = 'calculator'; root = (Join-Path $repo 'samples/Calculator/typescript') })) {
    Invoke-Scenario "engine-$($corpus.name)-babel" 'node' @('--trace-gc-nvp', '--expose-gc', (Join-Path $PSScriptRoot 'engine-babel.mjs'), $corpus.root) $repo @{ MUTATE_JS_CORE = $null } $engineParse
    Invoke-Scenario "engine-$($corpus.name)-rust" $core @('instrument', '--root', $corpus.root, '--emit-code') $repo @{ MUTATE_STATS = '1' } $engineParse -Discard
}

$out = Join-Path $PSScriptRoot "results/$($results.date).json"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$results | ConvertTo-Json -Depth 8 | Set-Content $out
Write-Host "Results: $out"
