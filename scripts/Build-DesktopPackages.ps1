[CmdletBinding()]
param(
    [string] $OutputRoot = 'artifacts/v1/packages',
    [ValidateSet('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64')]
    [string[]] $Rid = @('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64'),
    [switch] $AllowDirty
)
# Windows host with .NET 10 SDK, Python 3.12+ and MSVC x64 (for the x64 launcher).
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$revision = (git -C $repo rev-parse HEAD).Trim()
if ($revision -cnotmatch '^[a-f0-9]{40}$') { throw 'Expected a full Git revision.' }
$dirty = [bool](git -C $repo status --porcelain --untracked-files=normal)
if ($dirty -and !$AllowDirty) { throw 'Commit the release inputs first. -AllowDirty is for labeled local tests only.' }
[xml]$props = Get-Content -Raw -LiteralPath (Join-Path $repo 'Directory.Build.props')
$version = [string]$props.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$') { throw 'Invalid version.' }
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot)
$work = "$root-work"
if ((Test-Path -LiteralPath $root) -or (Test-Path -LiteralPath $work)) { throw 'Choose a new OutputRoot.' }
if (@($Rid | Select-Object -Unique).Count -ne $Rid.Count) { throw 'Duplicate RID.' }
$python = (Get-Command python -CommandType Application | Select-Object -First 1).Source
& $python -I -c 'import sys; sys.exit(sys.version_info < (3,12))'
if ($LASTEXITCODE) { throw 'Python 3.12+ is required.' }
New-Item -ItemType Directory -Path $work,$root | Out-Null
$targets = Join-Path $work 'IsolatedRestore.targets'
# Apply per project after the SDK resolves the obj directory, leaving normal package locks untouched.
'<Project><PropertyGroup><NuGetLockFilePath>$(MSBuildProjectExtensionsPath)publish.lock.json</NuGetLockFilePath><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup></Project>' | Set-Content -LiteralPath $targets -Encoding utf8

function Assert-PayloadVersion([string] $Base, [string] $Name) {
    $assembly = Join-Path $Base $Name
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
    $expected = if ($Name.StartsWith('launcher/')) { $version } else { $props.Project.PropertyGroup.FileVersion }
    if ($info.ProductVersion -cne "$version+$revision" -or $info.FileVersion -ne $expected) {
        throw "Unexpected source revision or file version for $Name ($($info.ProductVersion), $($info.FileVersion))"
    }
}

foreach ($platform in $Rid) {
    Write-Host "Publishing $platform from $revision"
    $lab = Join-Path $work $platform
    $pub = Join-Path $lab 'publish'
    $build = Join-Path $lab 'build'
    $project = Join-Path $repo 'src/FaultWitness.App/FaultWitness.App.csproj'
    & dotnet publish $project --configuration Release --runtime $platform --self-contained true --artifacts-path $build --output $pub `
        "-p:SourceRevisionId=$revision" "-p:CustomAfterMicrosoftCommonTargets=$targets" `
        -p:PublishTrimmed=false -p:PublishSingleFile=false -p:DebugSymbols=false -v:q
    if ($LASTEXITCODE) { throw "Publish failed for $platform." }
    Assert-PayloadVersion $pub 'FaultWitness.dll'
    if ($platform.StartsWith('win-')) {
        Assert-PayloadVersion $pub 'FaultWitness.exe'
    }
    if ($platform -eq 'win-x64') {
        & (Join-Path $PSScriptRoot 'Build-Launcher.ps1') -SourceRevision $revision -OutputRoot (Join-Path $lab 'launcher')
        Assert-PayloadVersion $lab 'launcher/FaultWitness.exe'
    }
    $options = @()
    if ($dirty) { $options += '--dirty' }
    & $python -I (Join-Path $PSScriptRoot 'desktop_package.py') $lab $root $platform $version $revision @options
    if ($LASTEXITCODE) { throw "Package verification failed for $platform." }
    if (!$AllowDirty -and ((git -C $repo rev-parse HEAD).Trim() -ne $revision -or
            (git -C $repo status --porcelain --untracked-files=normal))) {
        throw 'Source checkout changed during packaging. Discard this output.'
    }
}
Get-ChildItem -LiteralPath $root -Filter '*.sha256' | Sort-Object Name | ForEach-Object {
    Get-Content -LiteralPath $_.FullName
} | Set-Content -LiteralPath (Join-Path $root 'SHA256SUMS') -Encoding ascii
