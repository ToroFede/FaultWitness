# Check the actual archives in a fresh directory, without collecting local events.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Packages,
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision
)
$ErrorActionPreference = 'Stop'
$version = '1.0.0-public-preview.1'
$base = "FaultWitness-$version-win-x64"
$examples = "FaultWitness-$version-examples"
if (Test-Path -LiteralPath $Work) { throw 'Use an empty location for the extraction and the test profiles.' }
New-Item -ItemType Directory -Path $Work | Out-Null
$Work = (Resolve-Path -LiteralPath $Work).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
$hashes = @(Get-Content -LiteralPath "$Packages/SHA256SUMS")
if ($hashes.Count -ne 2) { throw 'Expected two archive hashes.' }
foreach ($name in $base,$examples) {
    $file = "$Packages/$name.zip"
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    if ("$hash  $name.zip" -notin $hashes) { throw "Archive checksum mismatch for $name" }
    $target = if ($name -eq $base) { $Work } else { "$Work/examples" }
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $file).Path, $target)
}
$root = Join-Path $Work $base
$manifest = Get-Content -Raw -LiteralPath "$root/manifest.json" | ConvertFrom-Json
if ($manifest.version -cne $version -or $manifest.revision -cne $Revision -or $manifest.dirty -or
    $manifest.rid -cne 'win-x64' -or $manifest.entryPoint -cne 'FaultWitness.exe') { throw 'Unexpected build' }
$entries = @($manifest.files.psobject.Properties)
$tree = @(Get-ChildItem -LiteralPath $root -File -Recurse -Force)
if ($tree.Count -ne $entries.Count + 1 -or ($tree | Where-Object { $_.FullName -match '[/\\]helper[/\\]|ElevatedHelper' })) {
    throw 'Unexpected or privileged payload'
}
foreach ($entry in $entries) {
    $path = [IO.Path]::GetFullPath((Join-Path $root $entry.Name))
    if (!$path.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.Value) { throw "File mismatch $($entry.Name)" }
}
foreach ($name in 'FaultWitness.exe','app/FaultWitness.exe','app/FaultWitness.dll') {
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo("$root/$name").ProductVersion -cne "$version+$Revision") {
        throw "Version mismatch $name"
    }
}
$previous = $env:FAULTWITNESS_DATA_DIRECTORY
try {
    foreach ($case in '01-renderbench','02-callback') {
        $profile = Join-Path $Work "Profile $case"
        New-Item -ItemType Directory $profile | Out-Null
        $env:FAULTWITNESS_DATA_DIRECTORY = $profile
        $sample = Join-Path $Work "examples/$case.json"
        if (!(Test-Path -LiteralPath $sample -PathType Leaf)) { throw 'Missing synthetic case' }
        foreach ($kind in 'launcher','reopen','overwrite') {
            $hostFile = if ($kind -eq 'launcher') { "$root/FaultWitness.exe" } else { "$root/app/FaultWitness.exe" }
            $outputFile = if ($kind -eq 'launcher') { "$profile/start.md" } else { "$profile/reopen.md" }
            $argsList = @('--review-smoke',('"'+$sample+'"'),('"'+$outputFile+'"'))
            $process = Start-Process -FilePath $hostFile -ArgumentList $argsList -WorkingDirectory $root -PassThru -WindowStyle Hidden
            try {
                if (!$process.WaitForExit(45000)) { throw "Timed out $case $kind" }
                $expectedExit = if ($kind -eq 'overwrite') { 8 } else { 0 }
                if ($process.ExitCode -ne $expectedExit) { throw "Unexpected exit $($process.ExitCode) $case $kind" }
            } finally { $process.Dispose() }
            $deadline = [DateTime]::UtcNow.AddSeconds(35)
            do {
                Start-Sleep -Milliseconds 250
                $text = if (Test-Path -LiteralPath $outputFile) {
                    Get-Content -LiteralPath $outputFile -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
                }
            } until ($text -or [DateTime]::UtcNow -gt $deadline)
            $code = if ($case -eq '01-renderbench') { '0xC0000005' } else { '0xC000041D' }
            if (!$text -or !$text.Contains($version) -or !$text.Contains($code) -or
                $text -match 'RenderBench|Setup%20Canvas|CanvasRuntime|synthetic-record|2026-12-|[a-fA-F0-9]{40}' -or
                $text.Length -gt 7000) { throw "Unexpected minimal report $case $kind" }
            $digest = (Get-FileHash -LiteralPath $outputFile -Algorithm SHA256).Hash
            if ($kind -eq 'launcher') { $initial = $digest }
            elseif ($initial -ne $digest) { throw "Unexpected change in $case $kind" }
            Write-Output "$case $kind OK $digest"
        }
    }
} finally { $env:FAULTWITNESS_DATA_DIRECTORY = $previous }
Write-Output "Validated $($tree.Count) files for $version+$Revision"
