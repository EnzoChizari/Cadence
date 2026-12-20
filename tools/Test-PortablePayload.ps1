param([Parameter(Mandatory)][string]$Directory, [switch]$Lite, [switch]$IncludeHelium)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
$application = 'WindowsSourceSwitcher.Tray'
$config = Get-Content -LiteralPath (Join-Path $root "$application.runtimeconfig.json") -Raw | ConvertFrom-Json
$options = $config.runtimeOptions
if ([bool]$options.configProperties.'Cadence.Lite' -ne $Lite.IsPresent) { throw 'Incorrect update channel.' }
$frameworks = if ($Lite) { $options.frameworks } else { $options.includedFrameworks }
foreach ($framework in 'Microsoft.NETCore.App','Microsoft.WindowsDesktop.App') {
    if ($frameworks.name -notcontains $framework) { throw "Missing runtime declaration: $framework" }
}
if ($Lite -and (Test-Path -LiteralPath (Join-Path $root 'coreclr.dll'))) { throw 'Lite must use the installed desktop runtime.' }

$deps = Get-Content -LiteralPath (Join-Path $root "$application.deps.json") -Raw | ConvertFrom-Json -AsHashtable
$target = $deps.runtimeTarget.name
if ($target -notlike '*/win-x64') { throw "Unexpected runtime target: $target" }
$assetCount = 0
foreach ($library in $deps.targets[$target].Values) {
    foreach ($kind in 'runtime','native','resources','runtimeTargets') {
        if (-not $library.Contains($kind)) { continue }
        foreach ($entry in $library[$kind].GetEnumerator()) {
            if ($kind -eq 'runtimeTargets' -and $entry.Value.rid -and $entry.Value.rid -ne 'win-x64') { continue }
            $asset = $entry.Key
            $name = Split-Path $asset -Leaf
            $paths = @((Join-Path $root $asset))
            if ($kind -eq 'resources') {
                $paths += Join-Path $root (Join-Path $entry.Value.locale $name)
            } else {
                $paths += Join-Path $root $name
            }
            if (-not ($paths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })) {
                throw "Missing runtime asset: $asset"
            }
            $assetCount++
        }
    }
}

if ((Get-FileHash -LiteralPath (Join-Path $root 'Cadence.exe')).Hash -ne
    (Get-FileHash -LiteralPath (Join-Path $root 'SourceSwitcher.exe')).Hash) {
    throw 'The compatibility launcher must match Cadence.exe.'
}
$nativeFiles = @('Cadence.exe', 'SourceSwitcher.exe', 'amd64/KernelTraceControl.dll', 'amd64/msdia140.dll')
if (!$Lite) { $nativeFiles += 'coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'vcruntime140_cor3.dll' }
if ($IncludeHelium) {
    $helper = 'browser-helper/WindowsSourceSwitcher.BrowserHost.exe'
    $nativeFiles += $helper
    if (!(Test-Path -LiteralPath (Join-Path $root 'browser/chromium/manifest.json') -PathType Leaf)) { throw 'Missing extension.' }
    if (Get-ChildItem -LiteralPath (Join-Path $root 'browser-helper') -File -Recurse -Filter '*.dll') {
        throw 'The helper must share the application runtime.'
    }
    # A direct launch must reach the host invocation check with no output on the native messaging channel.
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $root $helper))
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardError = $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (!$process.WaitForExit(10000)) { $process.Kill(); throw 'Browser helper did not exit.' }
        if ($process.ExitCode -ne 1 -or $process.StandardOutput.ReadToEnd() -or
            $process.StandardError.ReadToEnd() -notlike '*only its configured*') { throw 'Browser helper startup check failed.' }
    } finally { $process.Dispose() }
}
foreach ($name in $nativeFiles) {
    $path = Join-Path $root $name
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($path))
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw "Invalid executable: $name" }
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
            throw "Expected an x64 executable or library: $name"
        }
    } finally { $reader.Dispose() }
}
Write-Output "Portable x64 payload verified: $assetCount manifest assets and $($nativeFiles.Count) native binaries."
