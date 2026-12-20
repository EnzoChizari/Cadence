# Cadence changelog

## v1.6.1

- Cadence moves your settings, logs, audio cache and Fooyin report to %APPDATA%\Cadence on first launch. Existing Cadence settings take priority. Conflicting files are kept with a unique suffix.
- If you use Fooyin Now Playing, open Settings → Rate detection in Cadence after updating. Choose Copy file path and paste it into Fooyin’s Path field once.
- For a fresh install, choose Cadence-Lite-win-x64.zip (about 11 MB) with the .NET 8 Desktop Runtime for Windows x64, or Cadence-win-x64.zip (about 80 MB) with the runtime included. The other two packages support older updaters.
- Upgrading from 1.5.x also removes the browser helper and tab controls. Browsers still appear as regular Windows audio sources.

## v1.6.0

- For a fresh installation, use Cadence-Lite-win-x64.zip if you have the .NET 8 Desktop Runtime for Windows x64. Choose Cadence-win-x64.zip to include the runtime. Both offer the same features. The other downloads are for older updaters.
- The GitHub repository, project files and fresh installations now use the Cadence name. Existing installations can use Check for updates to preserve settings and sign-in shortcuts.
- Removed the browser extension, helper and tab controls. Browsers still work as regular Windows audio sources, with one rate for the app. You can remove the old Tab Link extension from your browser.

## v1.5.6

- The regular Windows ZIP is about 80 MB, down from 124 MB. Cadence and its browser helper now share one bundled copy of .NET. Extract the whole folder as usual.
- The new Lite ZIP is about 12 MB and requires the .NET 8 Desktop Runtime for Windows x64. Both downloads include the same features. Lite installations prefer Lite updates. Existing installations keep the self-contained package.
- Fixed browser helper recognition when you launch the app with Cadence.exe. The helper stays in its original folder so existing registrations carry over.

## v1.5.5

- Fixed a duplicate Discord row after updates. When the new Discord version opens an audio session, Cadence moves your pin, favorite, master selection and manual format settings to that version.

## v1.5.4

- Fooyin can now follow track depth while using a manual sample rate. An active Fooyin session with a manual depth and no detected rate keeps the current output rate.
- Select Fooyin as master to see Now Playing setup and report status under **Settings → Rate detection**. Copy the file path and format directly into Fooyin.
- Improved stereo USB DAC compatibility for the FiiO K11 and similar outputs. If Windows rejects a PCM format, Cadence can try another driver-reported layout at the same rate, depth and channel count. This includes 24-bit samples carried in 32 bits.

## v1.5.3

- Settings opens faster from Diagnostics, Sources and Mixer. Returning through the sidebar now keeps your scroll position.

## v1.5.2

- **Source Switcher is now Cadence.** Your settings, startup task and shortcuts carry over. For a new installation, download the Cadence ZIP and run Cadence.exe. The SourceSwitcher download is the same build for older updaters.
- Fixed the white Settings scrollbar that could appear after **Check for updates**, while download progress changed, or when focus moved the page. The dark track now follows the current scroll position.
- Update checks use a smaller buffer and avoid an extra copy of the release information.
- The mixer uses less temporary memory when levels stay steady. A shared session no longer forces other meters to reopen every second. If a meter fails, the mixer waits for a fresh session check before retrying it. Other apps keep updating at the normal rate.

## v1.5.1

- Source Switcher uses less temporary memory when grouping apps and matching Windows audio streams. Moving a volume slider no longer makes the notification worker check every session for expiry.
- The tray skips a redundant refresh after a completed stream scan and combines bursts of session notifications. Changes during a scan still trigger a retry.
- A format change now waits only for the remaining stability delay and checks fresh sessions before applying. If the output or session read fails, the next valid reading starts a new stability check. Apple Music keeps its separate playback checks.

## v1.5.0

- **Filter brief sounds** helps prevent short notifications from changing your DAC format. Regular apps with only Windows audio activity wait two seconds. Favorites, pins and apps reporting media playback keep the half-second delay. Turn the filter off in Settings to restore the previous timing.
- Right-click the tray icon to choose or release the master, toggle switching and priority, or check for updates. Hover to see the master, bit depth and sample rate. Sources now has a **Set master** button.
- Source Switcher rechecks audio sessions before an automatic handoff and retries interrupted Windows media subscriptions. This release includes the Apple Music and audio session crash fixes from v1.4.2.
- The hidden tray skips unnecessary stream scans and avoids repeated log entries when Apple Music is closed.
- GitHub updates check public releases first, show download progress and verify the packaged app version. The updater restores the previous build if the new process exits with an error during its first six seconds.

## v1.4.2

- Fixed crashes when Apple Music's Windows media session changes or disappears.
- Fixed a crash when Windows temporarily cannot supply the selected output's audio session collection. Source Switcher keeps polling and retries event registration.

## v1.4.1

- Added **Start with Windows** to the tray icon's right-click menu. Its checkmark reads the actual login task state; changing it takes effect for the current Windows user and starts the app minimized. Existing task permissions are preserved.
- The Sources priority summary includes fullscreen only while fullscreen app priority is enabled.
- Removed light native dropdown separator/frame remnants, including focus changes and scaled layouts. Keyboard focus remains visible with an amber edge.
- Refresh dark scrollbars after window activation, deactivation, modal enablement and DPI/theme changes, fixing white tracks appearing after returning to the app. Refreshes are event-driven and coalesced; no background polling was added.

## v1.4.0

- Improved Apple Music format identification and switching recovery, including compatible 16-bit output. Lossless details can be read automatically while Apple Music is in front. Catalog fallback remains an estimate.
- Spotify can read 16- or 24-bit lossless from its open File quality card. Fooyin track exports and linked integer WAV/native FLAC headers can supply source depth. Unknown or converted float precision holds the current depth; automatic depth remains experimental.
- Chrome/Helium extension 0.5.1 adds optional early detection on one site or all websites, including permitted embedded players. Supported stream headers can be captured before Follow. Protected, inaccessible and unsupported media can remain unknown.
- Reduced background work and retained memory. The balanced runtime memory policy preserves detector deadlines and mixer cadence. Local controller checks were around 128–150 MiB RAM and 0.15% average CPU during browser playback; startup and switching can have higher peaks.
- Recover abandoned audio traces after crashes, add graceful shutdown for maintenance, and avoid unnecessary player UI-component loading. Browser grants are cached with permission-change invalidation and fresh frame checks.
- Sources display known bit depth before sample rate. Stability fixes retain master selection through brief Apple Music stream restarts and improve pause/handoff handling.
- Update checks run at startup and every 30 minutes, with an amber tray/Settings badge and a changelog before installation. Public release updates no longer require GitHub sign-in.
- Windows x64 ZIP includes the desktop runtime, browser helper/extension, license notices and corresponding source. Reload the extension after updating. Windows/shared-mode conversion and player-specific limitations still apply.

## v1.3.2

- Marked automatic bit-depth selection as experimental in Settings and Sources. Manual depth overrides remain available.

## v1.3.1

- Windows x64 release ZIP filenames include the version, such as SourceSwitcher-v1.3.1-win-x64.zip.
- This release also includes a compatibility copy so earlier builds can update in the app.
- The update screen shows the GitHub sign-in command when a credential is missing.
- Settings reserves room for automatic-source status so the Rate detection card stays steady.
- Float streams from Fooyin, VLC, and other players still supply the sample rate. Auto keeps the current bit depth until there is usable evidence or a manual override.
- Spotify's submitted stream depth remains visible in Diagnostics. Auto holds the current depth because Spotify can convert the original track before submitting it.

## v1.3.0

### Source controls

- Click a source once to select it for Favorite and Pin. Double-click it to make it master.
- Save a master bit-depth override for an individual app while Follow source bit depth is enabled.
- Spotify's 32-bit Windows stream no longer sets the output depth in Auto. A known 16- or 24-bit track can use a manual depth.

### Updates

- Redesigned the update window with version information, formatted scrolling notes, and a fixed amber Update button.

## v1.2.5

- Reduced the Apple Music format-switch preflight and measured signal return separately from timeline confirmation.
- Kept Rate detection checkbox colors and card layout steady during audio changes.

## v1.2.4

- Settings and the update changelog use dark scrollbars, including while the changelog is open over Settings.

## v1.2.3

- With both Apple Music catalog estimates and Follow source bit depth enabled, the controller uses the same track's estimated rate and depth together.
- Follow source bit depth now handles 32-bit float streams such as those submitted by Fooyin.
- Diagnostics distinguish Apple Music's estimated depth from the Windows stream's submitted precision.

## v1.2.2

- The target-rate dropdown shows only rates supported by the selected output at its current bit depth and channel count.
- Unavailable saved overrides are explained below the dropdown and can be replaced by Auto or a supported rate.

## v1.2.1

- Review the changelog before downloading an update. Choose Close to come back later or Update to install it.
- GitHub releases now include notes for each version.

## v1.2.0

- Enable Follow source bit depth in Settings to match observed 16-, 24-, or 32-bit integer PCM.
- See your selected output's highest probed sample rate at each bit depth in Settings.
- An amber exclamation mark beside Settings marks an available update.

## v1.1.2

- Renamed Controls to Settings.

## v1.1.1

- Automated testing and private Windows x64 release publishing.
