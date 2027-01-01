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
        FrameworkElement ChoiceField(string label, string[] options, string value, Action<string> change) =>
            Stack(Text(label, 12, muted), Choice(options, value, v => _ = Guard(() =>
            {
                change(v); Save(); return Task.CompletedTask;
            })));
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
            Toggle("Prefer USB and switch transports for the same phone", prefs.Switch, v => prefs.Switch = v)),
            Card(Text("Streaming", 17, ink, true), Text("Changes apply to the next session. Desktop width also sets mirror resolution limit.", 13, muted),
                Row(ChoiceField("Profile", Profile.Presets.Select(x => x.Name).Append("Custom").ToArray(), prefs.Quality.Name,
                    v => { if (v != "Custom") { prefs.Quality = Profile.Presets.First(x => x.Name == v); Navigate(page); } }),
                    ChoiceField("Video codec", ["h264","h265","av1"], prefs.Codec, v => prefs.Codec = v),
                    ChoiceField("Decoder", ["auto","d3d11va","disabled"], prefs.Decoder, v => prefs.Decoder = v),
                    ChoiceField("Shortcut key", ["lalt","ralt","lctrl","rctrl","lsuper","rsuper"], prefs.Modifier, v => prefs.Modifier = v)),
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
                Text("Uses H.264 at up to 60 FPS. Selects 720p, 900p or 1080p from recent ADB round trips when launching a stream. Turn off to use manual settings.", 13, muted)),
            Card(Text("Phone display  ·  Mirror & Android desktop", 17, ink, true),
                Toggle("Keep Android awake while streaming", prefs.KeepDesktopActive, v => prefs.KeepDesktopActive = v),
                Toggle("Side button controls phone screen only (experimental)", prefs.SideButton, v => prefs.SideButton = v),
                Text("On the next session, a side-button sleep request wakes Android again and darkens the phone panel. Press again to show it. Includes keep-awake. For phones with lock type None; a lock screen may still require you to unlock.", 13, muted)),
            Card(Text("EasyTransfer", 17, ink, true),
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
            $"Session: {running?.Mode.ToString() ?? "Idle"}  {fps}   Profile: {prefs.Quality.Name}\n";
        report.Text = Summary() + "\n" + string.Join("\n", log);
        Add(Card(Text("Connection report", 17, ink, true),
            Text("Review before sharing. Logs and display details may include device IDs, network addresses or local paths.", 13, muted),
            report, Row(RunBtn("Check device", async () =>
            {
                var serial = Serial;
                var data = new StringBuilder(Summary());
                data.AppendLine(await adb.Run(["version"], Token));
                data.AppendLine(await adb.Shell(serial, "getprop ro.product.model; getprop ro.build.version.sdk; ls -l /dev/uhid", Token));
                data.AppendLine(await adb.ListDisplays(serial, Token));
                report.Text = data.AppendLine(string.Join("\n",log)).ToString();
            }, true), Btn("Export report", () =>
            {
                var picker = new SaveFileDialog { FileName = "EasyDeX-diagnostics.txt", Filter = "Text file|*.txt" };
                if (picker.ShowDialog() == true) File.WriteAllText(picker.FileName, report.Text);
            }), Btn("Open data folder", () => Open(Home)))));
    }
}
