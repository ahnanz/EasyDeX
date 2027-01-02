<img src="assets/EasyDeX.png" width="80" alt="EasyDeX logo">

# EasyDeX · by NanzLab

Windows 11 x64 companion for Galaxy phones. **0.3.2-alpha** adds a dedicated Universal Mirror tab for Android phones and tablets alongside the existing Galaxy features. Hardware validation is still required; see [test matrix](docs/validation.md).

| Release stage | Versions | Example tag |
| --- | --- | --- |
| Alpha | 0.1.0 through 0.5.x | `v0.1.0-alpha` |
| Beta | 0.6.0 through 0.9.x | `v0.6.0-beta` |
| Stable | 1.0.0 onward | `v1.0.0` |

## Get started

1. [Download the Windows installer](https://github.com/ahnanz/EasyDeX/releases/download/v0.3.0-alpha/EasyDeX-Setup-win-x64.exe) and choose whether to add a desktop shortcut. Alternatively, extract the portable ZIP **before** running `EasyDeX.exe`.
2. Open **Connect → Set up EasyDeX**. The first run requires internet access to fetch the official scrcpy 5.2 Windows archive with ADB. The app checks SHA-256 before extracting it.
3. On the phone, tap **Settings → About phone → Software information → Build number** seven times.
4. For USB, enable **Developer options → USB debugging**, use a data cable and approve the computer. For Wi-Fi, join the same network. Click **Connect → Show QR code** on the PC. On the phone, use **Developer options → Wireless debugging → Pair device with QR code**. The QR session expires after two minutes. If mDNS discovery fails, choose **Pair device with pairing code**, then use the separate connection address from the main Wireless debugging screen.
5. Pairing confirmation takes you to Home. Select the authorized connection in the top right and choose **Start Android Desktop** or **Start mirroring**. By default the Windows pointer can leave the stream. Use **F11** for fullscreen or **left Alt + Q** to end a session.

**Android shell** opens a persistent, line-based ADB shell on the selected device. Enter sends a command. Leaving the page or switching devices closes the session. It does not provide a full terminal emulator.

## Displays

| Mode | How it works |
| --- | --- |
| Mirror | scrcpy video, audio, UHID keyboard and absolute pointer over USB or Wi-Fi. The handset and PC show the same content. |
| Universal Mirror | Separate H.264 mirror for Android phones and tablets, with SDK input, View only and Compatibility options. |
| Android desktop | Requests an Android 17 virtual display with desktop eligibility. The phone chooses the launcher; this does not force Samsung DeX. |
| Wireless DeX | Windows Wireless Display receives Miracast. Start DeX manually on the phone, select the PC, then scan displays and select the new ID in EasyDeX. Try **Input only** with the scrcpy control window focused, or **Capture display** if the display is capturable. |
| Apps | Searches launchable Android packages and starts an app on a new virtual display. Star frequent apps. |

Video opens in a separate scrcpy or Wireless Display window. Native DeX requires compatible Wi-Fi Direct hardware, drivers and phone firmware. USB provides ADB transport; a USB cable alone does not start Samsung DeX. Input routing on secondary displays depends on One UI. When changing the connection, a stream may restart. Recordings and secondary display IDs require manual restart.

### Universal Mirror

Authorize the device over USB (Android 5.0+) or use wireless debugging pairing (Android 11+). Open **Universal Mirror**, then use the connected device's **Start Mirror** button. No Samsung software or DeX support is required. Audio forwarding requires Android 11 or newer.

Pairing and connecting are separate steps. If automatic discovery cannot find the connection port, enter the IP address and port from the *main* Wireless debugging screen in **Connect a paired device**. The pairing-dialog port is different and the connection port may change. Saved addresses are shortcuts, not proof a device is currently connected.

Choose **View only** when remote input is restricted. **Compatibility** limits the long edge to 1280 pixels at up to 30 FPS, uses software decoding and disables audio. Universal Mirror retries once with these settings after an early startup error, retaining View only if selected. Device policies and protected content can restrict capture.

### Desktop independence and phone power

When Android reports that the phone lock screen is showing, EasyDeX overlays a full-width taskbar on Desktop. Navigation is on the left, app search and shortcuts in the middle, and Files, connection, phone battery and the PC clock on the right. Search uses Android package names. Shortcuts target Samsung Phone, Google Messages and Samsung Camera; availability depends on installed apps and One UI restrictions. This overlay cannot restore Samsung’s native taskbar or override lock-screen restrictions. Select **Settings → Desktop & input → EasyDeX desktop taskbar → Always** if One UI does not report lock state.

Desktop and App sessions default to a **1600 × 900 workspace at 160 dpi**. Wi-Fi quality limits the encoded video rather than changing Android's layout. The initial Windows client scales down to fit the monitor work area. Choose 1920 × 1080 or 2560 × 1440 under **Settings → Desktop & input** and restart the stream if you want more workspace.

Desktop and App sessions target their virtual display with SDK key events, absolute pointer coordinates and scrcpy keep-active. EasyDeX requests a hidden Android software keyboard on these displays. To opt back in, enable **Show Android on-screen keyboard on virtual displays** and restart. The phone can still affect single-instance applications, shared clipboard, audio, lock screens and other system-wide state. Under **Settings → Desktop & input**, switch to **Captured (UHID)** for relative mouse input (tap left Alt to release). Disable display-targeted typing for a physical keyboard layout. Input-only sessions still use UHID.

When the stream has focus, **Left Alt+C** turns off the phone panel and **Left Alt+Shift+C** restores it. Ctrl+C stays available for copy. Windows registers the Alt shortcuts while the stream is foreground; both Alt keys can match. The dock has matching buttons. These commands use a separate control-only instance of the bundled scrcpy 5.2 server on the handset's display 0, with no second video stream. The first request may take a moment.

For phones with screen lock type **None**, optionally enable **Settings → Phone display → Side button controls phone screen only** before opening Mirror or Android desktop. This experimental mode watches for power-button sleep, requests wake, then switches the panel off. Press again to restore. Android stays accessible to the PC; this does not lock it. It never dismisses a lock screen. Both displays may briefly blank, and One UI may restrict panel control. Use **Diagnostics → Check device** during a failure to record power, display, focus and session information. Review before sharing.

## EasyTransfer

1. Open **EasyTransfer**. Use **Locations** in **This PC** and **Phone** to choose the two folders. Click a folder in the path to jump back to it. The star saves the current phone folder to Locations. Click the pencil to type a path and press Enter.
2. Search or sort each folder independently. Double-click a folder to open it. With the list focused, Backspace goes up, and Alt+Left / Alt+Right travel through that pane’s history.
3. Select files or folders. Check the destination beside **Copy to phone** or **Copy to PC**, then click it. The progress card shows speed, time remaining and verification. Expand **Transfer history** to review recent results.

- Hover at the **top center** of the video to reveal Files and screen controls. The controls hide after about 1.4 seconds away. Files closes when you switch away, press Escape or leave the drawer idle with the pointer outside it. Disable **Auto-hide controls and Files** in Desktop & input to keep them visible.
- **Explorer → stream:** hold the drag over the video until the destination appears, then release, or drop on the Files control. These targets use the verified queue. When the native scrcpy window receives a drop instead, it pushes directly to the configured folder without queue verification and treats APKs as install requests. Default folder: `/sdcard/Download`. Change it under **Settings → EasyTransfer** before launching.
- **Stream → Explorer:** click **Files** on the stream and drag selected items from that drawer to Explorer. This browses Android shared storage; dragging pixels out of arbitrary Android apps does not expose the underlying file to Windows.
- Drag files and folders between panes or from Explorer onto the highlighted Galaxy pane. Run Explorer and EasyDeX at the same privilege level. Phone-to-Explorer drops use Windows virtual files. Requested files are staged and verified locally before opening their streams. Keep enough local disk space for staging and the final destination. For long paths or large exports use **Receive**.
- **Settings → EasyTransfer** defaults to **Maximum speed**, including on upgrade. **Adaptive** limits transfer speed to 6 or 2 MiB/s only during sustained high ADB latency on Wi-Fi video sessions. Input-only sessions are exempt. **Custom** sets a KiB/s limit on either transport. Speed and remaining time use the last two seconds per queued file. SHA-256 verification follows transfer.
- Select multiple entries with Ctrl or Shift. Double-click files to copy. Use Copy/Cut and Paste across panes; Cut is for individual files only and requires confirmation before removing verified originals.
- Files use ADB Sync on the default local server (127.0.0.1:5037). New transfers write temporary files, verify SHA-256 at both ends, and keep both names on conflicts. Pause/resume applies to a live queued stream; retry restarts a failed item. Completed folder contents may remain after cancellation. Transfers are limited to Android shared storage and Windows-compatible names; links are skipped.
- A disconnected phone can leave `.easy-*.part` files. Clean them up only when no transfers are running. Explorer drops and phone video previews use `%LOCALAPPDATA%\NanzLab\EasyDeX\Explorer`; staged folders older than one day are cleaned at startup.

## Preferences and privacy

Settings, downloaded tools and staged exports live in `%LOCALAPPDATA%\NanzLab\EasyDeX`. The portable version needs no installer but uses this same local profile. Pairing codes are sent over standard input; Android manages the ADB trust relationship. No cloud account or telemetry.

Settings include themes, profiles, codec, decoder, modifier key, capture/download destinations, tray behavior and reconnection. **Clipboard** uses scrcpy text sync, optional in-memory history, and manual PNG export. **Captures** saves screenshots, MKV video and MKA audio. Protected apps can restrict capture. Review **Diagnostics** before sharing a report.

## Low-delay Wi-Fi

Use **Displays → Sample link** before launching a Wi-Fi stream. For best results, use a nearby 5 or 6 GHz access point and, if available, connect the PC to that access point by Ethernet. Windows Wireless Display still needs a compatible Wi-Fi adapter for native DeX.

**Optimize Wi-Fi for low delay** is off by default. Upgrades retain saved choices. **Settings → Reset settings to defaults** restores manual streaming and keeps favorites, saved folders and pairing.

EasyDeX uses a persistent ADB shell channel. Two-second sampling pauses during streaming when neither the visible dashboard, performance overlay nor Adaptive transfers need it. Median and 90th-percentile round trips are estimates of connection responsiveness, **not** input-to-screen latency or measured bandwidth. When enabled, optimization chooses a starting profile based on the most recent 12 samples:

| ADB round trips | Landscape video limit | H.264 target |
| --- | --- | --- |
| Median under 14 ms and p90 under 28 ms | 1080p | 8 Mbps |
| Median ≥30 ms or p90 ≥65 ms | 720p | 4 Mbps |
| Intermediate or insufficient samples | 900p | 6 Mbps |

All three aim for up to 60 FPS, no added video buffering and a 35 ms audio buffer target. Mirror mode applies the long-edge limit and preserves the phone's aspect ratio. Scrcpy defaults to automatic hardware decoding. Transfer pacing updates live; video profile changes require a stream restart. These are initial tuning heuristics, not benchmarks. For a manual override or if audio breaks up, disable **Optimize Wi-Fi for low delay** in Settings. For minimum contention, pause transfers. Samsung and Windows control Miracast encoding, not scrcpy.

## Build and publish

Windows 11, .NET 10 SDK, PowerShell. Inno Setup 6 is required only for `-Installer`.

```powershell
dotnet build EasyDeX.sln
dotnet test tests/EasyDeX.Tests
dotnet run --project src/EasyDeX.App
./scripts/package.ps1 -Installer
```

`artifacts/` contains the self-contained portable ZIP and optional installer. The core and tests are cross-platform; desktop execution requires Windows.

To push to a new **empty** GitHub repository, commit your work locally if needed, then:

```powershell
git remote add origin https://github.com/YOUR-ACCOUNT/EasyDeX.git
git push -u origin main
```

Pull requests and `main` pushes build, test and package on Windows. Set the numeric `VersionPrefix` in `src/EasyDeX.App/EasyDeX.App.csproj`; the build derives the stage suffix automatically. Pushing a matching `v*` tag creates a draft release with both packages. Alpha and Beta drafts are marked as GitHub prereleases. Review the [third-party notices](THIRD-PARTY-NOTICES.md) and choose your project license before public distribution.
