using System.Text;
using System.Reflection;
using Microsoft.Win32;

namespace EasyDeX;

public partial class MainWindow
{
    static readonly string ReleaseVersion = typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    void Preferences()
    {
        var size = new TextBox { Text = prefs.Quality.Size.ToString(), Width = 90 };
        var fpsLimit = new TextBox { Text = prefs.Quality.Fps.ToString(), Width = 70 };
        var rate = new TextBox { Text = prefs.Quality.Mbps.ToString(), Width = 70 };
        var cap = new TextBox { Text = prefs.CustomKiB.ToString(), Width = 110 };
        var dropPath = new TextBox { Text = prefs.DropFolder };
        FrameworkElement ChoiceField(string label, string[] options, string value, Action<string> change, string? help = null)
        {
            var title = Group(new StackPanel { Orientation = Orientation.Horizontal }, Text(label, 12, muted));
            if (help != null)
            {
                var icon = Text("\uE946", 15, accent);
                icon.FontFamily = new FontFamily("Segoe Fluent Icons");
                icon.Padding = new Thickness(7,2,5,2);
                icon.Cursor = System.Windows.Input.Cursors.Help;
                icon.Focusable = true;
                icon.ToolTip = new ToolTip { Content = Text(help, 13, ink), Background = surface,
                    MaxWidth = 360, Padding = new Thickness(14), BorderBrush = edge };
                ToolTipService.SetInitialShowDelay(icon, 150);
                ToolTipService.SetShowDuration(icon, 30000);
                System.Windows.Automation.AutomationProperties.SetName(icon, help);
                title.Children.Add(icon);
            }
            return Stack(title, Choice(options, value, v => _ = Guard(() =>
            {
                change(v); Save(); return Task.CompletedTask;
            })));
        }
        FrameworkElement Folder(string title, string path, Action<string> change) =>
            Stack(Text(path, 13, muted), Btn(title, () =>
            {
                var picker = new OpenFolderDialog { InitialDirectory = path };
                if (picker.ShowDialog() != true) return;
                change(picker.FolderName);
                Save(); Navigate(page);
            }));
        Add(Card(Text("Appearance & behavior", 17, ink, true),
            ChoiceField("Theme", ["System","Dark","Light"],prefs.Theme,v => { prefs.Theme = v; Theme(); Navigate(page); }),
            Toggle("Minimize to the notification area", prefs.Tray, v => prefs.Tray = v),
            Toggle("Reconnect after interruptions", prefs.Reconnect, v => prefs.Reconnect = v),
            Toggle("Prefer USB and switch transports for the same phone", prefs.Switch, v => prefs.Switch = v),
            Btn("Reset settings to defaults", () =>
            {
                if (MessageBox.Show(this, "Restore default preferences, including download and capture locations? Files, favorites, saved folders and pairing are kept. Restart the stream to apply session changes.",
                    "Reset settings", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                prefs = prefs.Defaults();
                Save();
                clips.Clear();
                local = null;
                Theme();
                UpdateLink();
                Navigate("Settings");
                Notify("Default settings restored.");
            })),
            Card(Text("Desktop & input", 17, ink, true),
                ChoiceField("EasyDeX desktop taskbar", ["When locked", "Always", "Off"], prefs.NavigationBar, v => prefs.NavigationBar = v),
                Text("Adds navigation, app shortcuts and status when the phone lock screen hides Samsung’s taskbar. Choose Always if lock detection is unavailable.", 13, muted),
                ChoiceField("Android workspace · 160 dpi", ["1600 × 900", "1920 × 1080", "2560 × 1440"],
                    $"{prefs.DesktopWidth} × {prefs.DesktopWidth * 9 / 16}", v => prefs.DesktopWidth = int.Parse(v.Split(' ')[0])),
                Text("Desktop and app windows keep this layout even when Wi-Fi lowers the video resolution. Restart the stream after changing it.", 13, muted),
                ChoiceField("Mouse mode", ["Seamless", "Captured (UHID)"], prefs.CaptureMouse ? "Captured (UHID)" : "Seamless",
                    value => prefs.CaptureMouse = value != "Seamless"),
                Text("Seamless uses the Windows pointer and absolute positions. Use captured mode for relative input in games. Input-only sessions always use capture.", 13, muted),
                Toggle("Route PC typing to the virtual desktop", prefs.LocalKeyboard, v => prefs.LocalKeyboard = v),
                Text("Disable for physical keyboard emulation if your keyboard layout requires it. Changes apply at session start.", 13, muted),
                Toggle("Show Android on-screen keyboard on virtual displays", prefs.ShowDesktopIme, v => prefs.ShowDesktopIme = v),
                Toggle("Show Files and phone controls on the stream", prefs.StreamDock, v => prefs.StreamDock = v),
                Toggle("Auto-hide controls and Files (hover at top center to reveal)", prefs.AutoHideDock, v => prefs.AutoHideDock = v),
                Toggle("Show FPS, skipped frames and ADB round trips", prefs.PerformanceOverlay, v => prefs.PerformanceOverlay = v)),
            Card(Text("Streaming", 17, ink, true), Text("Width limits encoded video, not Android layout. Changes apply to the next session.", 13, muted),
                Row(ChoiceField("Profile", Profile.Presets.Select(x => x.Name).Append("Custom").ToArray(), prefs.Quality.Name,
                    v => { if (v != "Custom") { prefs.Quality = Profile.Presets.First(x => x.Name == v); Navigate(page); } }),
                    ChoiceField("Video codec", ["h264","h265","av1"], prefs.Codec, v => prefs.Codec = v),
                    ChoiceField("Decoder", ["auto","d3d11va","disabled"], prefs.Decoder, v => prefs.Decoder = v,
                        "auto — Try the GPU first, then fall back to the CPU.\n\nd3d11va — Request GPU decoding through Windows Direct3D 11.\n\ndisabled — Decode on the CPU. Try this for graphics glitches."),
                    ChoiceField("Shortcut key", ["lalt","ralt","lctrl","rctrl","lsuper","rsuper"], prefs.Modifier, v => prefs.Modifier = v,
                        "l / r = left / right. alt = Alt, ctrl = Ctrl, super = Windows. Choose Alt to keep Ctrl shortcuts available.\n\nTap to release a captured mouse. Hold with H for Home, B for Back, S for Recents or Q to quit.\n\nF11 toggles fullscreen. Left Alt+C turns the phone panel off; add Shift to restore it.\n\nEasyDeX: Ctrl+Shift+X stops streaming. F5 refreshes the page.")),
                Row(Stack(Text("Width",12,muted),size), Stack(Text("FPS",12,muted),fpsLimit), Stack(Text("Mbps",12,muted),rate)),
                Btn("Apply custom profile", () =>
                {
                    if (!int.TryParse(size.Text, out int w) || w is < 640 or > 4096 || w % 32 != 0 ||
                        !int.TryParse(fpsLimit.Text, out int f) || f is < 1 or > 120 ||
                        !int.TryParse(rate.Text, out int b) || b is < 1 or > 100)
                        throw new ArgumentException("Width 640–4096 (multiple of 32), FPS 1–120, Mbps 1–100.");
                    prefs.Quality = new("Custom", w, f, b);
                    Save(); Navigate(page);
                }),
                Toggle("Forward Android audio", prefs.Audio, v => prefs.Audio = v),
                Toggle("Start in fullscreen", prefs.Fullscreen, v => prefs.Fullscreen = v),
                Toggle("Optimize Wi-Fi for low delay (overrides profile & codec)", prefs.Adaptive, v => prefs.Adaptive = v),
                Text("Uses H.264 at up to 60 FPS. Selects a 720p, 900p or 1080p video limit from recent ADB round trips. Turn off to use manual settings.", 13, muted)),
            Card(Text("Phone display  ·  Mirror & Android desktop", 17, ink, true),
                Toggle("Keep phone awake when mirroring", prefs.KeepDesktopActive, v => prefs.KeepDesktopActive = v),
                Toggle("Side button controls phone screen only (experimental)", prefs.SideButton, v => prefs.SideButton = v),
                Text("Virtual desktops stay active independently. Left Alt+C requests phone panel off, Left Alt+Shift+C restores it. Side-button mode attempts to wake Android after a power-button sleep and toggle the panel. It cannot dismiss a lock screen.", 13, muted)),
            Card(Text("EasyTransfer", 17, ink, true),
                Text("Stream drop folder (existing shared storage folder)", 13, muted), dropPath,
                RunBtn("Set drop folder", async () =>
                {
                    var value = dropPath.Text.TrimEnd('/');
                    var safe = Paths.Quote(value);
                    if (await adb.Shell(Serial, $"if [ -d {safe} ]; then echo yes; fi", Token) != "yes")
                        throw new IOException("Choose an existing folder under /sdcard.");
                    prefs.DropFolder = value;
                    Save();
                    Notify("Drop folder saved. Restart the stream to apply.");
                }),
                ChoiceField("Transfer speed", ["Maximum speed", "Adaptive","Custom"], prefs.TransferMode,
                    v => { prefs.TransferMode = v; UpdateLink(); }),
                Text("Maximum speed removes limits. Adaptive slows copies only when Wi-Fi latency stays high during video streaming. Custom applies to USB and Wi-Fi.", 13, muted),
                Row(cap, Btn("Apply custom KiB/s", () =>
                {
                    if (!int.TryParse(cap.Text, out var value) || value is < 64 or > 524288)
                        throw new ArgumentException("Enter a limit from 64 to 524288 KiB/s.");
                    prefs.CustomKiB = value;
                    prefs.TransferMode = "Custom";
                    UpdateLink(); Save(); Navigate(page);
                }))),
            Card(Text("Storage", 17, ink, true),
                Folder("Choose downloads folder", prefs.Downloads, x => { prefs.Downloads = x; local = x; }),
                Folder("Choose captures folder", prefs.Captures, x => prefs.Captures = x)),
            Card(Text($"EasyDeX  {ReleaseVersion}   /   NanzLab", 17, ink, true),
                Text("Independent Windows client built around Genymobile scrcpy 5.2. No telemetry.", 14, muted),
                Btn("Third-party project", () => Open("https://github.com/Genymobile/scrcpy"))));
    }

    void Diagnostics()
    {
        var report = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 310 };
        string Summary() => $"EasyDeX {ReleaseVersion}  ·  {Environment.OSVersion}\nTools installed: {adb.Ready}\n" +
            $"{system.Text}\nBattery: {battery.Text}   Free: {space.Text}   ADB: {link}\n" +
            $"Session: {running?.Mode.ToString() ?? "Idle"}  {fps}   Profile: {prefs.Quality.Name}\n" +
            $"Virtual display: {desktopId?.ToString() ?? "—"}   Input: {(running == null ? "—" : activeInput)}\n" +
            $"Side-button mode: {prefs.SideButton}   Panel helper: {(panelControl == null ? "Idle" : "Started")}\n";
        report.Text = Summary() + "\n" + string.Join("\n", log);
        Add(Card(Text("Connection report", 17, ink, true),
            Text("Review before sharing. Logs and display details may include device IDs, network addresses or local paths.", 13, muted),
            report, Row(RunBtn("Check device", async () =>
            {
                var serial = Serial;
                var data = new StringBuilder(Summary());
                data.AppendLine(await adb.Run(["version"], Token));
                data.AppendLine(await adb.Shell(serial, "getprop ro.product.model; getprop ro.build.version.sdk; ls -l /dev/uhid; " +
                    "dumpsys power | grep -E 'mWakefulness=|mLastSleepReason=|mLastWakeReason=|Display Power:|groupId='; " +
                    "dumpsys display | grep -E 'mDisplayId=|mDisplayGroupId=|mScreenState=|mDisplayState=|EasyDeX' | head -80; " +
                    "dumpsys window displays | grep -E 'mTopFocusedDisplayId|mDisplayId=' | head -20; true", Token));
                if (running == null) data.AppendLine(await adb.ListDisplays(serial, Token));
                report.Text = data.AppendLine(string.Join("\n",log)).ToString();
            }, true), Btn("Export report", () =>
            {
                var picker = new SaveFileDialog { FileName = "EasyDeX-diagnostics.txt", Filter = "Text file|*.txt" };
                if (picker.ShowDialog() == true) File.WriteAllText(picker.FileName, report.Text);
            }), Btn("Open data folder", () => Open(Home)))));
    }
}
