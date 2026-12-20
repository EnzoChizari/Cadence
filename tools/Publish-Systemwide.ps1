param(
    [string]$OutputDirectory,
    [string]$Dotnet = 'dotnet',
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent,
    [switch]$FriendDistribution,
    [switch]$LegacyUpdater
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if ($FriendDistribution -and $Runtime -ne 'win-x64') { throw 'The shareable distribution requires win-x64.' }
if ($LegacyUpdater -and !$FriendDistribution) { throw 'Legacy updater packages require -FriendDistribution.' }
$project = Join-Path $repo 'systemwide\Cadence.Tray\Cadence.Tray.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
if (-not $OutputDirectory) {
    $folder = if ($FrameworkDependent) { "Cadence-$version-$Runtime-lite" } else { "Cadence-$version-$Runtime" }
    if ($LegacyUpdater) { throw 'Choose a separate legacy output folder.' }
    $OutputDirectory = Join-Path $repo "dist\$folder"
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output folder. Mixing old runtime files can break the app.' }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$legacy = if ($LegacyUpdater) { 'true' } else { 'false' }
$friend = if ($FriendDistribution) { 'true' } else { 'false' }
$releaseProperties = if ($FriendDistribution) { @('-p:DebugType=none', '-p:DebugSymbols=false', '-p:IncludeSourceRevisionInInformationalVersion=false') } else { @() }
& $Dotnet publish $project -c Release -r $Runtime --self-contained $selfContained -p:PublishReadyToRun=false -p:LegacyUpdater=$legacy -p:FriendDistribution=$friend @releaseProperties -o $OutputDirectory --nologo
if ($LASTEXITCODE -ne 0) { throw 'Tray publish failed.' }
$application = if ($LegacyUpdater) { 'WindowsSourceSwitcher.Tray' } else { 'Cadence.Tray' }
$launcher = Join-Path $OutputDirectory "$application.exe"
if ($FriendDistribution) {
    $portableLauncher = Join-Path $OutputDirectory 'Cadence.exe'
    Move-Item -LiteralPath $launcher -Destination $portableLauncher
    $launcher = $portableLauncher
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'cadence-portable.txt'), [string]$version)
    if ($LegacyUpdater) {
        Copy-Item -LiteralPath $launcher -Destination (Join-Path $OutputDirectory 'SourceSwitcher.exe')
        [IO.File]::WriteAllText((Join-Path $OutputDirectory 'source-switcher-portable.txt'), [string]$version)
    }
    & (Join-Path $PSScriptRoot 'Test-PortablePayload.ps1') -Directory $OutputDirectory -Lite:$FrameworkDependent -LegacyUpdater:$LegacyUpdater
}
Write-Output ('Run ' + $launcher)
