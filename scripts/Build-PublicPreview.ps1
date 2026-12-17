# Windows 11 x64, PowerShell 7. Start at the repository root.
[CmdletBinding()]
param([string]$OutputRoot = 'artifacts/v1/public')
$ErrorActionPreference = 'Stop'
$revision = (git rev-parse HEAD).Trim()
$version = ([xml](Get-Content -Raw Directory.Build.props)).Project.PropertyGroup.Version
if ($version -cne '1.0.0-public-preview.1') { throw 'Unexpected preview label.' }
& "$PSScriptRoot/Build-DesktopPackages.ps1" -OutputRoot $OutputRoot -Rid win-x64
$examples = "FaultWitness-$version-examples.zip"
$paths = @('01-renderbench.json','02-callback.json','README.md') | ForEach-Object { Join-Path "$PSScriptRoot/../examples" $_ }
Compress-Archive -LiteralPath $paths -DestinationPath "$OutputRoot/$examples" -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath "$OutputRoot/$examples" -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $examples" | Add-Content -Encoding ascii -LiteralPath "$OutputRoot/SHA256SUMS"
& "$PSScriptRoot/validation/Test-WindowsPreview.ps1" -Packages $OutputRoot -Work "$OutputRoot-trial" -Revision $revision
if ((git rev-parse HEAD).Trim() -ne $revision -or (git status --porcelain)) { throw 'Source changed during validation.' }
Get-Content "$OutputRoot/SHA256SUMS"
