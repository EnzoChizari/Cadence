# Cadence

Cadence was previously called Source Switcher. Existing installations can update from **Settings → Check for updates**. Your settings, startup task and browser connection carry over.

**Choose which Windows app drives the sample rate of your DAC or playback device.**

Cadence lives in the Windows notification area. Choose a playback device and a source app, then follow the app's observed sample rate or set a rate yourself. If you regularly move between a music player, a video player, and other desktop apps, you can set priorities so the source changes with your listening.

[Download](https://github.com/EnzoChizari/source-switcher/releases) · [Quick start](#quick-start) · [Install the Chrome extension](#install-the-chrome-extension) · [How switching works](#how-switching-works) · [Troubleshooting](#troubleshooting) · [Changelog](SOURCE_SWITCHER_CHANGELOG.md)

## Quick start

Choose one Windows x64 ZIP. Both include the same features and browser extension.

- **Cadence** includes the .NET desktop runtime. Choose this if you're unsure or need an offline installation.
- **Cadence Lite** (the smaller `-lite.zip` download) uses an existing .NET 8 Desktop Runtime for Windows x64. To check, run `dotnet --list-runtimes` and look for `Microsoft.WindowsDesktop.App 8.0.x` in the x64 installation. Lite prefers the smaller download for future updates.

1. Download your ZIP from [GitHub Releases](https://github.com/EnzoChizari/source-switcher/releases/latest) and extract it into a fresh folder. The regular ZIP keeps the SourceSwitcher folder name for older updaters. Keep the two builds in separate folders.
2. Run `Cadence.exe` and click its icon in the Windows notification area. Check the hidden-icons menu if you don't see it.
3. In **Sources**, choose the DAC or playback device you want Cadence to control.
4. Start playback in a source app, select its row in **Sources** and click **Set master**. Double-clicking the row or pressing Enter also works. The master is the app whose format drives the selected output.
5. Leave the rate on **Auto** to follow the observed sample rate, or choose one of the rates supported by the selected output. Open **Diagnostics** to see the observed format and the controller's status.

Hover over the tray icon to see the selected master, bit depth and sample rate. Right-click for **Choose master**, **Release master**, switching controls and GitHub updates. To start it automatically, check **Start with Windows**.
It starts minimized when you sign in. Uncheck the same item to disable automatic startup.

## Install the Chrome extension

1. In Cadence, open **Settings → Browser integration**. Enable **Browser tab integration** and click **Register browser helper**.
2. In Chrome or Helium, open `chrome://extensions` and turn on **Developer mode**. Click **Load unpacked** and select `browser/chromium` inside the extracted Cadence folder.
3. On the tab you want to use, open **Cadence Tab Link** from the browser's Extensions menu. Click **Follow this tab**, or enable **Automatically follow the active tab**. Start playback and double-click your browser (which may be listed as `chrome`) in **Sources**.
4. To test the link, choose **Open PCM playback demo** in the extension. Follow the demo tab and play one test at a time.

After an app update, click **Reload** on the extension's card at `chrome://extensions` and reopen the media tab. Register the helper again if you move the app. On a new website, open the extension once to grant temporary access. Unsupported players can use the Windows stream rate when available. [Extension details](browser/chromium/README.md)

For earlier stream detection, click **Improve detection on this site**, approve the browser prompt, and reload the player once. **Early detection on all websites** also covers permitted embedded players, such as Kodik inside Animelib, without granting each player site separately. This captures supported streaming headers before Follow; it cannot expose every browser decoder or protected stream. Revoke permissions from the extension details page and reload open players.

## Choose a switching mode

| What you want to do | Where to start |
| --- | --- |
| Let one player control the output | Double-click the player in **Sources** and set the rate to **Auto**. |
| Use a fixed rate for one app | Make the app master and pick a supported rate from the rate menu. |
| Let the master follow playback | Mark preferred apps as favorites or pins, then enable **Auto-switch by source priority**. |
| Give a fullscreen app priority | Enable fullscreen priority separately. |
| Keep the output at a specific bit depth for one app | Enable **Follow source bit depth (experimental)** in **Settings**, then set a manual depth for that master in **Sources**. |
| Change an app's volume without switching sources | Open **Mixer** and use the controls for that app's session. |

## How switching works

**Source priority.** With automatic switching enabled, the order is eligible fullscreen audio when enabled, playing favorites, playing pins, then regular apps. A playing app generally keeps control against peers at the same priority. Use **Release master** to stop automatic following.

**Filter brief sounds** is on by default under **Settings → Automatic source selection**. Regular apps that report only Windows audio activity need two seconds of continuous activity to take over. Favorites, pins and apps reporting media playback need half a second. Turn the filter off to use half a second for all ordinary handoffs. Fullscreen priority and manual choices work independently.

**Format detection.** Cadence observes PCM streams submitted to Windows and uses supported formats for the selected shared-mode playback device. If the observation is missing, stale, ambiguous, or unsupported, it can hold the last confirmed format. Automatic rate detection uses Windows audio tracing and may require administrator elevation or appropriate tracing permissions.

**Sample rate and bit depth are separate.** Apple Music Auto can try a supported track depth and restore the previous output if a reduction leaves playback silent. Floating-point streams keep the current depth when the player provides no track format. A saved manual override lets you choose an exact depth.

| Source | What Auto depth follows |
| --- | --- |
| Apple Music | Depth from the open Lossless details or, when unavailable, an enabled catalog estimate. The output must support it. |
| Chrome and Helium | Integer depth from a supported WAV or native FLAC header in the linked tab. |
| Fooyin with Now Playing export | The active track's reported rate and depth. |
| Games and other apps with a clear integer stream | The PCM precision submitted to Windows. |
| Spotify desktop | The 16- or 24-bit lossless depth shown in the open File quality card. |
| VLC, browser media without depth, and floating-point streams | Keeps the current output depth when track precision is unavailable. |

For Apple Music, enable **Use Apple Music track format (catalog fallback)**. **Read Apple Music Lossless details automatically** briefly opens and closes its own panel while Apple Music is in front. It can identify a selected track while playback is paused, and waits for playback readiness before applying automatic format changes. You can also open the panel yourself. Cadence associates supported ALAC labels with the current title, artist, and album. When a new track starts with Apple Music in the background or minimized, the app can use its catalog estimate until the player report becomes available. **Follow source bit depth (experimental)** enables depth changes when supported. A label with only a sample rate supplies no track depth. Automatic handoffs hold the current output format while Apple Music is playing through it.

Cadence prefers the driver's extensible PCM format for Apple Music at 16-bit. If an active Apple Music session is silent on the legacy format while the track advances, Cadence can replace that format with extensible PCM at 16-bit. If 16-bit still fails, it can try a higher supported output depth. Sources show the track depth separately from the Windows output depth. A manual Apple Music depth uses the current output rate while the player is paused or the track rate is unavailable.

For Spotify, enable **Follow source bit depth (experimental)**, make Spotify the master, and click the **Lossless** badge in Spotify's player to open **File quality** for **This computer**. Keep the card open while listening. The reader supports the English 16- and 24-bit FLAC labels. Auto holds the output depth when the card is closed, the window is minimized, or the labels are unavailable.

### Connect Fooyin track metadata

1. Play through the selected Windows output, such as the **FiiO K11** USB DAC, in shared mode. Exclusive and ASIO playback bypass the Windows shared format that Cadence controls.
2. Make Fooyin the master in Cadence. Enable **Settings → Rate detection → Follow source bit depth**, then set **Master bit depth** to **Auto** in Sources.
3. In Fooyin, open **Settings → Playback → Now Playing**. Check **Enabled** and **File**. Leave **Append instead of overwrite** off. Enable **Track changes**, **Play and pause**, **Stop**, and **Every second**.
4. In Cadence, use **Copy file path** and **Copy format** under **Rate detection → Fooyin Now Playing**. Paste them into Fooyin's **Path** and **Format** fields respectively. The format is shown below.

```text
SSFOOYIN1|%isplaying%|%samplerate%|%bitdepth%|%datetime%
```

While playing a track, check the reported depth in **Settings** and compare it with **Diagnostics → Endpoint format**. The Windows mix may show 32-bit float independently of the output depth. If Fooyin omits the track depth or the report stops refreshing, Auto keeps the output depth. A manual rate can still follow the reported track depth. A manual depth takes precedence. [Fooyin format fields](https://docs.fooyin.org/en/latest/scripting/variables.html)

The [FiiO K11 USB specifications](https://fiio.com/k11_parameters) describe the hardware limit. Cadence uses the formats Windows reports for the connected device. For 24-bit playback, the driver may use three or four bytes per sample. Cadence checks the valid bits separately and verifies the endpoint after switching. Matching these settings alone cannot guarantee bit-perfect playback.

**Mixer.** View session activity and adjust volume or mute for supported sessions on the selected output. Some sessions are read-only when the app cannot safely identify or control them. The meters show Windows signal activity.

## Troubleshooting

For a read-only resource measurement, use `tools/Measure-ProcessResources.ps1` from the source checkout with the running executable path and a new report file. It reports both whole-machine CPU (as in Task Manager) and CPU relative to one logical core, plus working set and private committed memory. See [performance notes](PERFORMANCE.md) for the tested scope.

Maintainers can run `Cadence.exe --shutdown` before replacing files. This requests normal cleanup for that installation and Windows user; wait for the original process to exit. Closing the app's window still hides it to the tray.

| Symptom | What to check |
| --- | --- |
| Auto keeps the same rate | Confirm the intended app is master and playing. Check **Diagnostics** for stream evidence and try the refresh control. If audio tracing is unavailable, relaunch with the required permissions. |
| A manual rate is missing | The menu lists rates supported by the selected output at its current depth and channel count. Check that the intended device is selected. |
| The reported format differs from the file | A player can resample or convert audio before submitting it to Windows. Apple Music catalog data, when enabled, is an estimate. |
| Playback briefly goes silent on a switch | Changing the shared format can interrupt an active stream. Recovery depends on the player and device. A fixed manual rate can reduce format changes for that app. |
| The selected DAC is unavailable | Reconnect the device and check its status in **Diagnostics**. Cadence retains the selected output while it is absent. |

### Does this guarantee bit-perfect playback?

Cadence controls the Windows shared-mode output format. The format shown in Diagnostics describes the stream submitted to Windows, which can differ from the media file. Exclusive mode, ASIO, and native DSD are outside this workflow.

## Build and contribute

Install the .NET 8 SDK on Windows. Open [Cadence.sln](systemwide/Cadence.sln) in Visual Studio or run the tray project from the repository root.

```powershell
dotnet run --project .\systemwide\WindowsSourceSwitcher.Tray
```

The [contribution guide](CONTRIBUTING.md) covers the test commands and what to include in bug reports. Check the [security policy](SECURITY.md) for private vulnerability reporting and the [changelog](SOURCE_SWITCHER_CHANGELOG.md) for release history.

## Credits and license

We built Cadence around our own Windows tray workflow. Windows Lossless Switcher inspired the idea and provided selected components used in this project. See the [third-party notices](THIRD_PARTY_NOTICES.md) for attribution details.

Cadence is distributed under the [GNU General Public License v3.0 or later](LICENSE).

**This app is 100% vibe-coded.**
