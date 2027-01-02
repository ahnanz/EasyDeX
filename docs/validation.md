# Windows 11 / Galaxy S23 Ultra validation

## 0.3.2-alpha · Xiaomi and device selection

- [ ] Pair a Xiaomi 13 using QR and pairing code separately; verify connected status or clear manual connection instructions, including a changed connection port.
- [ ] With Galaxy and Xiaomi both connected, launch Xiaomi from its card and verify Samsung remains selected until explicitly switching. Confirm an active Galaxy session prompts before stopping.
- [ ] Test unauthorized and offline states, USB and Wi-Fi, reconnect via saved address, View only and Compatibility. Verify Universal Mirror settings do not change Samsung settings.

## 0.3.1-alpha · cross-device mirroring

- [ ] Connect an Android 5–10 phone by USB and check Universal Mirror works without audio or UHID. Repeat on an Android 11+ non-Samsung tablet over USB and wireless debugging with audio.
- [ ] Check pointer, rotation, typing, Ctrl+C and view-only input isolation. Switch devices and verify audio support is re-evaluated.
- [ ] Confirm an early Universal Mirror startup error retries once using 720p H.264, with saved preferences unchanged. Confirm stopping normally does not restart it.
- [ ] On Galaxy, confirm Home → Start mirroring retains UHID typing and Samsung panel shortcuts. Check Android Desktop, recording and Wireless DeX separately.

## 0.3.0-alpha priority checks

- [ ] Install over 0.2.4, check the optional desktop shortcut, launch from Start and verify saved settings.
- [ ] Browse both panes independently. Navigate Back, Forward and Up; filter and sort; open an invalid path and verify the previous folder remains usable.
- [ ] Copy in both directions, drag between panes and Explorer, then reopen EasyTransfer during a copy. Check progress, pause, resume, cancel, retry, history and destination contents.
- [ ] Test multi-select, folder creation, rename, preview, cut and paste, saved phone locations, light/dark mode and 125% Windows scaling.

## 0.2.4-alpha priority checks

- [ ] Verify QR and manual pairing display a dismissible success toast inside Home, with no modal dialog. Hover over the two Settings info icons in both themes.
- [ ] Hover over shell output, focus it, select text and scroll in both Windows themes. Background should remain dark and text readable.
- [ ] Lock and unlock during Desktop. Confirm the full-width overlay tracks window movement, resizing, mixed DPI and fullscreen, then disappears on unlock. Test app search and launches on the virtual display. Check the handset stays on its original screen.
- [ ] Reveal the top controls, test screen power, browse Downloads and Photos, and drag to and from Explorer.

## 0.2.3-alpha priority checks

- [ ] Pair via QR and code. Verify Home and success popup only after pairing succeeds. Launch both Desktop and Mirror from Home.
- [ ] Lock and unlock the phone during Desktop. Check Back, Home and Recents appear within a few seconds, target Desktop only and disappear on unlock. Check Always and Off, and confirm Mirror has no fallback.
- [ ] Reset preferences and reopen EasyDeX. Verify Wi-Fi optimization is off and favorites, saved folders and pairing remain.
- [ ] In Android shell, send `cd /sdcard` then `pwd`. Test Stop, Restart, device switching and disconnect during output.

## 0.2.2-alpha priority checks

- [ ] On the 1920 × 1200 monitor, launch Desktop with 720p and 900p video limits. In both cases check that the entire first row, search field and Android taskbar are visible. Repeat on Wi-Fi Auto and after resizing or maximizing the window.
- [ ] Focus app drawer Search and an Android text editor. Type with the PC keyboard and confirm the on-screen keyboard stays hidden. Check the handset keyboard remains available. Test the explicit on-screen keyboard opt-in after restarting.
- [ ] Hover at the top center, open Files and drag to Explorer. Ensure the drawer stays open during the drag, then hides after leaving it. Check Escape, the persistent controls option and fullscreen.

## 0.2.1-alpha priority checks

- [ ] Use Desktop, focus a document on the PC, open a different app on the handset and type in both. Check that keys go to the correct display. Rotate the handset and use Home/Back; note any effect on desktop focus or orientation.
- [ ] In Desktop and Mirror, compare Seamless with Captured (UHID) during app startup, rapid scrolling and CPU-heavy work. Record pointer jumps separately from frame skips. Enable the performance overlay for a comparison.
- [ ] Try Left Alt+C and Left Alt+Shift+C with the stream focused. Check Ctrl+C still copies and that Alt+C works normally in other Windows applications.
- [ ] On a phone with lock type None, enable the experimental side-button setting before starting the desktop. Press the side button twice, allowing recovery between presses. If blank, collect **Diagnostics → Check device** while blank, then again after handset wake. Repeat with Mirror.
- [ ] Drag a non-APK file onto the streaming video, wait for the destination and release. Check Downloads, SHA-256 verification and completion toast. Repeat with a folder. Then click **Files** on the video and drag phone files out of the drawer into Explorer.
- [ ] Confirm QR pairing and unrestricted transfers still work. Stop a session with the phone dark and ensure the panel is restored, the tool windows close and no helper remains running.

## 0.2.0-alpha priority checks

- [ ] Upgrade with an existing 0.1 profile; check Maximum speed, transfer a 500 MB file in each direction during desktop use, compare to the reported 16 MB/s baseline and confirm input stays responsive.
- [ ] Drag from Explorer into the Galaxy pane header, empty area and file list. Drag individual files, multiselect and folders back to Explorer. Check copy-only behavior, names, sizes and hashes.
- [ ] In Connect, cancel a QR session, regenerate, scan and verify the right phone connects. Try a network blocking mDNS and fall back to manual pairing.
- [ ] With lock type None, enable side-button mode. In both Desktop and Mirror press the handset side key, check that PC input and video recover and the handset goes dark. Press again, then repeat and close the stream with the handset dark. Check panel restoration and disconnect behavior. Record any blank interval and test Swipe separately.

Run on a test folder with expendable data. Record Windows build, firmware, GPU and wireless adapter, scrcpy version and connection type. These checks require a physical phone.

- [ ] Start with a fresh user profile. Confirm the installer, ZIP and verified tool setup. Check high DPI, keyboard navigation, dark/light themes and minimize/restore.
- [ ] Reject then approve USB debugging. Pair wirelessly with the correct separate ports. Check disconnection, reauthorization, sleep/resume and switching between transports. Connect a second phone and verify inputs never redirect to it.
- [ ] Mirror with UHID. Test typing, right click, wheel, drag, copy/paste and releasing capture with Alt. Confirm sound and clipboard opt-out.
- [ ] Start Android desktop and identify the actual launcher. Start an Android app and verify behavior when closing the virtual display.
- [ ] Launch Windows Wireless Display and start DeX from the phone. Compare display lists before/after. Verify pointer and keyboard reach the DeX desktop rather than the handset. Test input-only and secondary capture separately. Repeat over USB and wireless ADB.
- [ ] Transfer zero-byte, multi-gigabyte, Unicode, quoted and nested files. Drag both ways between panes and Explorer. Verify with independent hashes, name conflicts, no-space failure, cable removal, cancellation, pause/resume and retry.
- [ ] Check capture playback, app switching and tray cleanup. Review exported diagnostics for private data.
- [ ] Measure sustained frame rate, thermal behavior and latency under congestion; run an eight-hour session before marking a stable release.

## Wireless comparison

1. Fix phone position, access point, Windows refresh rate, and brightness. Test a repeating scrolling workload with the same app. Idle Android screens do not produce continuous frames.
2. Compare manual Balanced (1080p / 12 Mbps) with Optimize Wi-Fi enabled. Collect at least 12 ADB samples per run. Record resolution, bitrate target, displayed FPS and any skipped frames.
3. Repeat during a large upload and download with transfer pacing enabled, then disabled. Pause between runs. Check audio underruns and Wi-Fi disconnects.
4. For actual input latency, film the mouse button and the changing pixels on the PC monitor together at high frame rate. Count frames between click and visible response; report median and p95 over 30 clicks. Test native Wireless DeX separately.
