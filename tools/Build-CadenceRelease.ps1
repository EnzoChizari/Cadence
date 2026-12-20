param([Parameter(Mandatory)][string]$PackageDirectory, [string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'systemwide/Cadence.Tray/Cadence.Tray.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
$publish = Join-Path $PSScriptRoot 'Publish-Systemwide.ps1'
foreach ($legacy in $false, $true) {
    $root = if ($legacy) { Join-Path $PackageDirectory 'legacy' } else { $PackageDirectory }
    $standard = if ($legacy) { "SourceSwitcher-$version-win-x64" } else { "Cadence-$version-win-x64" }
    $common = @{ Dotnet = $Dotnet; FriendDistribution = $true; LegacyUpdater = $legacy }
    & $publish @common -OutputDirectory (Join-Path $root $standard)
    & $publish @common -FrameworkDependent -OutputDirectory (Join-Path $root "Cadence-$version-win-x64-lite")
}
