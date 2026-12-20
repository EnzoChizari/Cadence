param(
    [string]$OutputDirectory,
    [string]$Dotnet = 'dotnet',
    [string]$Runtime = 'win-x64',
    [switch]$FrameworkDependent,
    [switch]$IncludeLegacyBrowserTools,
    [switch]$FriendDistribution,
    [switch]$IncludeHelium
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if ($FriendDistribution -and ($Runtime -ne 'win-x64' -or $IncludeLegacyBrowserTools)) {
    throw 'The shareable distribution requires win-x64. Use -IncludeHelium for the current extension.'
}
$project = Join-Path $repo 'systemwide\WindowsSourceSwitcher.Tray\WindowsSourceSwitcher.Tray.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ }
if (-not $OutputDirectory) {
    $folder = if ($FrameworkDependent) { "Cadence-$version-$Runtime-lite" } else { "SourceSwitcher-$version-$Runtime" }
    $OutputDirectory = Join-Path $repo "dist\$folder"
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new output folder. Mixing old runtime files can break the app.' }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
$legacyBrowser = if ($IncludeLegacyBrowserTools) { 'true' } else { 'false' }
$browserHost = if ($IncludeLegacyBrowserTools -or $IncludeHelium) { 'true' } else { 'false' }
$friend = if ($FriendDistribution) { 'true' } else { 'false' }
$releaseProperties = if ($FriendDistribution) { @('-p:DebugType=none', '-p:DebugSymbols=false', '-p:IncludeSourceRevisionInInformationalVersion=false') } else { @() }
& $Dotnet publish $project -c Release -r $Runtime --self-contained $selfContained -p:PublishReadyToRun=false -p:IncludeLegacyBrowserTools=$legacyBrowser -p:IncludeBrowserHost=$browserHost -p:FriendDistribution=$friend @releaseProperties -o $OutputDirectory --nologo
if ($LASTEXITCODE -ne 0) { throw 'Tray publish failed.' }
$launcher = Join-Path $OutputDirectory 'WindowsSourceSwitcher.Tray.exe'
if ($FriendDistribution) {
    $portableLauncher = Join-Path $OutputDirectory 'Cadence.exe'
    Move-Item -LiteralPath $launcher -Destination $portableLauncher
    # Installed clients through v1.5.1 require this exact filename to validate and restart.
    Copy-Item -LiteralPath $portableLauncher -Destination (Join-Path $OutputDirectory 'SourceSwitcher.exe')
    $launcher = $portableLauncher
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'source-switcher-portable.txt'), [string]$version)
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $OutputDirectory
    Copy-Item -LiteralPath (Join-Path $repo 'THIRD_PARTY_NOTICES.md') -Destination $OutputDirectory
    Copy-Item -LiteralPath (Join-Path $repo 'FRIEND_START_HERE.txt') -Destination (Join-Path $OutputDirectory 'START HERE.txt')
}
if ($IncludeHelium) {
    $extension = Join-Path $OutputDirectory 'browser\chromium'
    New-Item -ItemType Directory -Path $extension -Force | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $repo 'browser\chromium') -File |
        Where-Object { $_.Extension -in '.js', '.json', '.html', '.css', '.md' } |
        Copy-Item -Destination $extension
}
if ($FriendDistribution) {
    & (Join-Path $PSScriptRoot 'Test-PortablePayload.ps1') -Directory $OutputDirectory -Lite:$FrameworkDependent -IncludeHelium:$IncludeHelium
}
Write-Output ('Run ' + $launcher)



