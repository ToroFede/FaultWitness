#requires -Version 7.0
# Run on Windows 11 ARM64 against a trusted CI artifact built from the requested revision.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-f]{40}\z')][string]$Revision,
    [Parameter(Mandatory)][string]$Examples
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$version = '1.0.0-public-preview.1'
$package = "FaultWitness-$version-win-arm64"
$os = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
if (!$IsWindows -or [Environment]::OSVersion.Version.Build -lt 22000 -or $os -ne 'Arm64') {
    throw 'Windows 11 on ARM64 is required.'
}
Write-Output "Host $([Runtime.InteropServices.RuntimeInformation]::OSDescription) $os"
if (![IO.Path]::IsPathFullyQualified($Archive) -or ![IO.Path]::IsPathFullyQualified($Examples)) {
    throw 'Supply absolute paths for the package and examples.'
}

function Expand-ArmPackage([string]$ZipPath, [string]$Destination) {
    $file = Get-Item -LiteralPath $ZipPath
    if ($file.Extension -ine '.zip' -or $file.Length -gt 160MB) { throw 'Unexpected archive format or size.' }
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        if ($zip.Entries.Count -lt 1 -or $zip.Entries.Count -gt 1024) { throw 'Unexpected ZIP entry count.' }
        $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $total = 0L
        $buffer = [byte[]]::new(65536)
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            $total += $entry.Length
            # The packer emits files only, below one versioned directory.
            if (!$name.StartsWith("$package/", [StringComparison]::Ordinal) -or
                $name.Length -gt 200 -or $name -cnotmatch '\A[A-Za-z0-9._/-]+\z' -or
                $name -match '(^|/)(?:helper|app)/|ElevatedHelper' -or !$names.Add($name) -or
                (($entry.ExternalAttributes -shr 16) -band 0xf000) -notin 0,0x8000 -or
                ($entry.ExternalAttributes -band 0x410) -or $entry.Length -gt 64MB -or $total -gt 384MB) {
                throw 'Unexpected, duplicate or oversized package entry.'
            }
            foreach ($part in $name.Split('/')) {
                if (!$part -or $part.EndsWith('.') -or $part -match '^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)') {
                    throw 'Unsafe Windows path component.'
                }
            }
            $path = [IO.Path]::GetFullPath($name, $Destination)
            if (!$path.StartsWith("$Destination\", [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected ZIP path.' }
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
            $source = $entry.Open()
            try {
                $output = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
                try {
                    while (($count = $source.Read($buffer, 0, $buffer.Length)) -gt 0) {
                        if ($output.Length + $count -gt $entry.Length) { throw 'ZIP length exceeded.' }
                        $output.Write($buffer, 0, $count)
                    }
                    if ($output.Length -ne $entry.Length) { throw 'Truncated ZIP entry.' }
                } finally { $output.Dispose() }
            } finally { $source.Dispose() }
        }
    } finally { $zip.Dispose() }
}

function Assert-ArmImage([string]$Path) {
    $pe = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($pe.ReadUInt16() -ne 0x5a4d) { throw 'Invalid DOS header.' }
        $pe.BaseStream.Position = 60
        $pe.BaseStream.Position = $pe.ReadUInt32()
        if ($pe.ReadUInt32() -ne 0x4550 -or $pe.ReadUInt16() -ne 0xaa64) {
            throw "Expected a native ARM64 image for $([IO.Path]::GetFileName($Path))."
        }
    } finally { $pe.Dispose() }
}

function Assert-ArmPackage([string]$Root) {
    $manifest = Get-Content -LiteralPath "$Root/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.version -cne $version -or $manifest.revision -cne $Revision -or
        $manifest.dirty -isnot [bool] -or $manifest.dirty -or $manifest.rid -cne 'win-arm64' -or
        $manifest.entryPoint -cne 'FaultWitness.exe' -or
        ($manifest.files.Keys -match '(^|/)helper/|ElevatedHelper')) { throw 'Unexpected package identity or privileged helper.' }
    $tree = @(Get-ChildItem -LiteralPath $Root -File -Recurse -Force)
    if ($tree.Count -ne $manifest.files.Count + 1) { throw 'Manifest file count mismatch.' }
    foreach ($item in $tree) {
        $name = [IO.Path]::GetRelativePath($Root, $item.FullName).Replace('\','/')
        if ($name -ceq 'manifest.json') { continue }
        if (!$manifest.files.ContainsKey($name) -or $manifest.files[$name] -notmatch '\A[0-9a-f]{64}\z' -or
            (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash -ne $manifest.files[$name]) {
            throw "Manifest mismatch for $name"
        }
    }
    foreach ($name in 'FaultWitness.exe','FaultWitness.dll') {
        if ([Diagnostics.FileVersionInfo]::GetVersionInfo("$Root/$name").ProductVersion -cne "$version+$Revision") {
            throw "Unexpected version for $name"
        }
    }
    foreach ($name in 'FaultWitness.exe','coreclr.dll','hostfxr.dll','hostpolicy.dll','e_sqlite3.dll') {
        Assert-ArmImage "$Root/$name"
    }
    $runtime = (Get-Content -LiteralPath "$Root/FaultWitness.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    $deps = Get-Content -LiteralPath "$Root/FaultWitness.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    $target = $deps.runtimeTarget.name
    $framework = $runtime.includedFrameworks[0]
    if ($target -cne '.NETCoreApp,Version=v10.0/win-arm64' -or $framework.name -cne 'Microsoft.NETCore.App' -or
        !$deps.targets[$target].ContainsKey("FaultWitness/$version") -or
        !$deps.targets[$target].ContainsKey("runtimepack.Microsoft.NETCore.App.Runtime.win-arm64/$($framework.version)")) {
        throw 'Missing self-contained .NET 10 ARM64 runtime.'
    }
    Write-Output "Verified $($tree.Count) files for $version+$Revision"
}

function Invoke-ArmReview([string]$Case, [string]$Code) {
    $sample = Join-Path $Examples "$Case.json"
    $reference = Join-Path $PSScriptRoot "../../examples/$Case.json"
    if ((Get-Item -LiteralPath $sample).Length -gt 64KB -or
        [IO.File]::ReadAllText($sample).Replace("`r`n", "`n") -cne [IO.File]::ReadAllText($reference).Replace("`r`n", "`n")) {
        throw "Expected the shipped synthetic example $Case."
    }
    $profileDir = Join-Path $work "Profile $Case"
    [void][IO.Directory]::CreateDirectory($profileDir)
    foreach ($step in 'first','reopen','overwrite') {
        $report = Join-Path $profileDir $(if ($step -eq 'first') { 'first.md' } else { 'reopen.md' })
        $start = [Diagnostics.ProcessStartInfo]::new("$root/FaultWitness.exe")
        $start.UseShellExecute = $false
        $start.WorkingDirectory = $root
        $start.WindowStyle = 'Hidden'
        $start.CreateNoWindow = $true
        foreach ($key in @($start.Environment.Keys)) {
            if ($key -match '^(FAULTWITNESS_|FW_)') { [void]$start.Environment.Remove($key) }
        }
        $start.Environment['FAULTWITNESS_DATA_DIRECTORY'] = $profileDir
        foreach ($argument in '--review-smoke',$sample,$report) { $start.ArgumentList.Add($argument) }
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (!$process.WaitForExit(45000)) {
                if (!$process.HasExited) { $process.Kill($true) }
                throw "Timed out on $Case $step"
            }
            $expected = if ($step -eq 'overwrite') { 8 } else { 0 }
            if ($process.ExitCode -ne $expected) { throw "Unexpected exit $($process.ExitCode) on $Case $step" }
        } finally { $process.Dispose() }
        if ((Get-Item -LiteralPath $report).Length -gt 32KB) { throw 'Oversized report.' }
        $text = [IO.File]::ReadAllText($report)
        if (!$text.Contains("FaultWitness $version") -or !$text.Contains($Code) -or $text.Length -gt 7000 -or
            $text -match 'RenderBench|Setup(%20| )Canvas|CanvasRuntime|synthetic-record|2026-12-|\d+\.\d+\.\d+\.\d+|[0-9a-f]{40}|[0-9a-f]{8}-[0-9a-f]{4}-' -or
            $text.Contains($profileDir) -or $text.Contains($sample)) { throw "Unexpected minimal report on $Case $step" }
        $digest = (Get-FileHash -LiteralPath $report -Algorithm SHA256).Hash
        if ($step -eq 'first') { $initial = $digest }
        elseif ($initial -ne $digest) { throw "Report changed on $Case $step" }
        Write-Output "$Case $step OK $digest"
    }
}

$temp = Join-Path ([IO.Path]::GetTempPath()) ('FaultWitness-arm-' + [guid]::NewGuid().ToString('N'))
$work = (New-Item -ItemType Directory -Path $temp).FullName
$root = Join-Path $work $package
Expand-ArmPackage $Archive $work
Assert-ArmPackage $root
Invoke-ArmReview '01-renderbench' '0xC0000005'
Invoke-ArmReview '02-callback' '0xC000041D'
