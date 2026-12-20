# Build and run Cadence

Requires Windows and .NET 8 SDK. Automatic PCM tracing needs administrator elevation or suitable Windows ETW rights. The submitted PCM format is distinct from original media rate. Current behavior and limitations: [portable instructions](../PORTABLE_README.md), [0.10.3 validation](../research/VALIDATION_0.10.3_2026-11-02.md).

From the repository root in PowerShell:

```powershell
dotnet restore .\systemwide\Cadence.Tray\Cadence.Tray.csproj
dotnet build .\systemwide\Cadence.Tray\Cadence.Tray.csproj -c Release --no-restore
dotnet test .\tests\Cadence.Core.Tests\Cadence.Core.Tests.csproj -c Release
dotnet test .\tests\Cadence.Tray.Tests\Cadence.Tray.Tests.csproj -c Release
dotnet test .\tests\Cadence.Upstream.Tests\Cadence.Upstream.Tests.csproj -c Release
dotnet run --project .\systemwide\Cadence.Tray\Cadence.Tray.csproj -c Release --no-build
```

The tray suite uses Windows Forms and native interfaces and must run on Windows. Node.js and Python are not required by the running app. Cadence.sln also contains the upstream Apple Music app; the separate tray host references its selected services through WindowsShared.

## Publish

Self-contained, including its runtime:

```powershell
pwsh -File .\tools\Publish-Systemwide.ps1 -OutputDirectory .\dist\Cadence-win-x64
```

Smaller framework-dependent package, requiring .NET 8 Desktop Runtime x64:

```powershell
pwsh -File .\tools\Publish-Systemwide.ps1 -FrameworkDependent -OutputDirectory .\dist\Cadence-win-x64-framework-dependent
```

Use a new destination folder; the script refuses mixed old/new runtime files. Add `-Dotnet <SDK-executable>` if dotnet is not on PATH. Start `Cadence.Tray.exe` from the complete published folder. x64 is the locally tested target; ARM64 requires separate hardware validation.

The Windows release includes notices and corresponding GPL source. To build the current Lite and standard packages, run the release build script described in [SYSTEMWIDE.md](../SYSTEMWIDE.md).

## Read-only inspection and QA

`Cadence.Tray.exe --inspect <new-report.json>` reports endpoints/formats; `--mixer-inspect`, `--meter-read` and `--stream-read` expose their named read-only diagnostics. `--smoke-test <new-report.json>` renders example UI states to PNG without changing audio settings; example screenshots do not verify playback. Inspect mode output paths may contain local process paths and device identities, so review before sharing publicly.

`tools/Measure-ProcessResources.ps1 -Executable <absolute-exe> -ReportPath <new-report.json> -Seconds 120` samples one exact existing process; it does not force GC, trim the working set or change audio settings. Working set, private committed memory and managed heap are different quantities.

The current native priority QA uses owned temporary PCM clients and restores preferences, without changing the endpoint rate. Earlier WAV playback, format/peak/volume and resource measurements remain in their dated reports. Current receipts are under `research/0.10.3-validation/`; larger fixtures and harnesses remain in the development workspace. Physical listening and physical unplug/replug require separate acceptance.

Application/multi-DAC profiles, Rust migration, browser/web integration and device PEQ are out of scope. Architecture/history remains in [SYSTEMWIDE.md](../SYSTEMWIDE.md), with older browser descriptions explicitly historical.
