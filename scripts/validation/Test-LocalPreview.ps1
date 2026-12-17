# Run with pwsh -NoProfile -File in a fresh process. Output is confined to a new directory.
[CmdletBinding()]
param([string] $Run = 'preview')
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $Run -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,40}$') { throw 'Use Windows PowerShell 7 and a simple run name.' }
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
Set-Location -LiteralPath $repo
$result = Join-Path $repo "artifacts/v1/$Run"
if (Test-Path -LiteralPath $result) { throw 'Choose a new run name.' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
foreach ($variable in [Environment]::GetEnvironmentVariables().Keys) {
    if ($variable -match '^(FAULTWITNESS_|FW_)') { [Environment]::SetEnvironmentVariable($variable, $null, 'Process') }
}
$env:TEMP = $env:TMP = "$result/tmp"
$env:FAULTWITNESS_DATA_DIRECTORY = "$result/profile"
$destinations = @{
    FW_RENDER = 'renders'
    FAULTWITNESS_SYSTEM_REVIEW_OUTPUT = 'system'
    FW_ICON_OUTPUT = 'mark'
    FW_MOTION = 'motion'
    FAULTWITNESS_UNIFIED_OUTPUT = 'unified'
    FAULTWITNESS_VISUAL_OUTPUT = 'desktop'
    FAULTWITNESS_STAGE4C_FINAL_OUTPUT = 'legacy'
    FAULTWITNESS_FW_4CF_02_OUTPUT = 'legacy/geometry'
    FAULTWITNESS_STAGE4C_OUTPUT = 'legacy/c'
    FAULTWITNESS_STAGE5_VISUAL_OUTPUT = 'inventory'
    FAULTWITNESS_PASS2D2_VISUAL_OUTPUT = 'widths'
    FAULTWITNESS_CAPTURE_VISUAL_OUTPUT = 'capture'
    FAULTWITNESS_PASS2D3_VISUAL_OUTPUT = 'feedback'
}
New-Item -ItemType Directory -Force $env:TEMP,$env:FAULTWITNESS_DATA_DIRECTORY | Out-Null
foreach ($key in $destinations.Keys) {
    $location = Join-Path $result $destinations[$key]
    New-Item -ItemType Directory -Force $location | Out-Null
    [Environment]::SetEnvironmentVariable($key, $location, 'Process')
}
$env:FAULTWITNESS_GUIDED_SCREENSHOT = "$result/renders/guided.png"
git rev-parse HEAD > "$result/commit.txt"
git status --porcelain > "$result/worktree.txt"
[ordered]@{
    OS = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    Architecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    CPU = $env:PROCESSOR_IDENTIFIER
    Processors = [Environment]::ProcessorCount
    Sdk = (dotnet --version)
    Method = 'Sequential Release test hosts. Avalonia Headless with Skia, synthetic sources and in-memory UI interactions. No physical display timing.'
} | ConvertTo-Json > "$result/host.json"
dotnet restore FaultWitness.slnx -p:NuGetAuditMode=all --locked-mode *> "$result/restore.log"
if ($LASTEXITCODE) { Get-Content "$result/restore.log" -Tail 30; throw 'Locked restore failed. See restore.log.' }
dotnet build FaultWitness.slnx -c Release --no-restore -p:RunAnalyzers=true *> "$result/build.log"
Get-Content "$result/build.log" -Tail 6
if ($LASTEXITCODE) { throw 'Compilation failed. See build.log.' }
dotnet package list --project FaultWitness.slnx --vulnerable --include-transitive --no-restore --format json > "$result/audit.json"
if ($LASTEXITCODE) { throw 'Package audit failed.' }
$audit = Get-Content -Raw "$result/audit.json" | ConvertFrom-Json
$failed = $false
if ($audit.problems -or ($audit.projects | Where-Object { $_.frameworks })) { $failed = $true }
$summary = foreach ($project in 'Core','Design','Rules','Export','Windows','UI') {
    # Never export a log from the host or enable live data collection.
    $extra = switch ($project) {
        'Windows' { '--filter','FullyQualifiedName!~Evtx_EmptyExportWithImpossibleRecordId_IsReadable' }
        'UI' { '--filter','FullyQualifiedName!~LiveUxValidationTests.&FullyQualifiedName!~WhatChangedLiveValidationTests.' }
        default { @() }
    }
    dotnet test "tests/FaultWitness.$project.Tests" -c Release --no-build @extra --logger "trx;LogFileName=$project.trx" --results-directory $result *> "$result/$project.log"
    if ($LASTEXITCODE) {
        Get-Content "$result/$project.log" -Tail 40 | ForEach-Object { Write-Host $_ }
        $failed = $true
    }
    [xml] $report = Get-Content -LiteralPath "$result/$project.trx" -Raw
    $totals = $report.TestRun.ResultSummary.Counters
    if ([int]$totals.total -lt 1 -or $totals.total -ne $totals.passed) { $failed = $true }
    Write-Host "$project  $($totals.passed)/$($totals.total)"
    [pscustomobject]@{ Project = $project; Total = [int]$totals.total; Passed = [int]$totals.passed; Failed = [int]$totals.failed; Skipped = [int]$totals.notExecuted }
}
$summary | Export-Csv -LiteralPath "$result/results.csv"
if ($failed) { throw 'Inspect the audit and test logs for failed checks.' }
