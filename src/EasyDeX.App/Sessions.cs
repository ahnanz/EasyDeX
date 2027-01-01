using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;

namespace EasyDeX;

public partial class MainWindow
{
    Process? stream;
    CancellationTokenSource? panel;
    Task panelTask = Task.CompletedTask;
    PanelControl? panelControl;
    int? desktopId;
    string activeInput = "";
    StreamTools? streamTools;

    async Task MonitorPanel(Task previous, PanelControl controller, bool watch, CancellationTokenSource scope)
    {
        using (scope)
        {
            try
            {
                await previous;
                if (!scope.IsCancellationRequested)
                    await controller.Run(watch, scope.Token);
            }
            catch (Exception ex)
            {
                if (!scope.IsCancellationRequested)
                    StreamNotice("Panel control: " + (ex is OperationCanceledException ? "Phone did not confirm the power change." : ex.Message));
            }
            finally { if (panel == scope) { panel = null; panelControl = null; } }
        }
    }

    void StreamNotice(string text)
    {
        Notify(text);
        streamTools?.ShowMessage(text);
    }
    void PanelPower(bool visible)
    {
        if (running is not { Mode: Mode.Mirror or Mode.Desktop or Mode.App } session) return;
        if (panelControl == null) BeginPanel(session, false);
        panelControl!.SetVisible(visible);
    }
    void BeginPanel(Session session, bool watch)
    {
        panel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var owner = panel;
        panelControl = new PanelControl(adb, session.Serial, message => { if (panel == owner) StreamNotice(message); });
        panelTask = MonitorPanel(panelTask, panelControl, watch, panel);
    }
    void EndTools()
    {
        panel?.Cancel();
        panel = null;
        panelControl = null;
        streamTools?.Dispose();
        streamTools = null;
        desktopId = null;
    }
    Session? running;
    (Session Session, string? Id)? pending;
    string fps = "";
    readonly TextBlock streamLabel = new() { VerticalAlignment = VerticalAlignment.Center };
    int display;
    readonly List<string> clips = [];

    void SessionBar()
    {
        UpdateLink();
        Controls.Children.Clear();
        if (running == null && pending == null) return;
        streamLabel.Foreground = muted;
        streamLabel.Text = running == null ? "Reconnecting   " : $"{running.Mode}   {fps}   ";
        Controls.Children.Add(streamLabel);
        Controls.Children.Add(Btn("Stop", Stop));
    }

    void Stop()
    {
        EndTools();
        pending = null;
        var p = stream;
        timer.Interval = TimeSpan.FromSeconds(4);
        stream = null;
        running = null;
        SessionBar();
        if (p != null) Terminate(p);
    }
    static async void Terminate(Process p)
    {
        try
        {
            if (!p.HasExited && p.CloseMainWindow())
                await Task.WhenAny(p.WaitForExitAsync(), Task.Delay(4000));
            if (!p.HasExited) p.Kill();
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    void Start(Session session)
    {
        if (session.Serial != Serial) throw new IOException("The active phone changed.");
        if (running != null && MessageBox.Show(this, "End the current session and start a new one?", "Switch session",
            MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Stop();
        var wireless = phone!.Wireless && prefs.Adaptive && session.Mode is not (Mode.Control or Mode.Audio)
            ? link.Recommended : null;
        var area = Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
        var info = Bridge.Command(adb.Scrcpy, session.Arguments(prefs, wireless, area.Width, area.Height));
        info.Environment["ADB"] = adb.Adb;
        var p = Process.Start(info) ?? throw new IOException("scrcpy did not start.");
        stream = p;
        running = session;
        if (prefs.SideButton && session.Mode is Mode.Desktop or Mode.Mirror) BeginPanel(session, true);
        if (session.Mode is Mode.Desktop or Mode.Mirror or Mode.App)
        {
            try { streamTools = new StreamTools(this, p, session); }
            catch (Exception e) { Notify("Stream controls unavailable: " + e.Message); }
        }
        activeInput = session.Mode == Mode.Audio ? "Audio only" :
            (session.Captured(prefs) ? "UHID mouse" : "Absolute mouse") +
            (session.Virtual && prefs.LocalKeyboard ? " · display-targeted keys" : " · UHID keys");
        fps = "";
        SessionBar();
        var quality = wireless ?? prefs.Quality;
        if (session.Mode == Mode.UniversalMirror)
        {
            activeInput = session.ViewOnly ? "View only" : "Android keyboard and mouse";
            Notify($"Universal Mirror   ·   {(session.Compatibility ? "Compatibility" : quality.Name)}   ·   {activeInput}");
        }
        else Notify($"Starting {session.Mode}   ·   {quality.Name}   ·   {activeInput}");
        _ = Guard(() => Watch(p, session));
    }

    async Task Watch(Process p, Session session)
    {
        using (p)
        {
            var elapsed = Stopwatch.StartNew();
            string? error = null;
            async Task Pump(StreamReader reader)
            {
                while (await reader.ReadLineAsync() is string line)
                {
                    if (stream != p) continue;
                    if (session.Virtual && Regex.Match(line, @"New display: .*\(id=(\d+)\)") is { Success: true } id)
                        desktopId = int.Parse(id.Groups[1].Value);
                    if (line.Contains("Pushing ") || line.Contains("Installing "))
                        StreamNotice("Sending drop to Android…");
                    if (line.Contains("successfully pushed to") || line.Contains("successfully installed") ||
                        line.Contains("Failed to push") || line.Contains("Failed to install"))
                        StreamNotice(line);
                    if (Regex.Match(line, @"\d+ fps(?: \(\+\d+ frames skipped\))?", RegexOptions.IgnoreCase) is { Success: true } match)
                    {
                        fps = match.Value;
                        streamLabel.Text = $"{session.Mode}   {fps}   ";
                    }
                    if (line.Contains("ERROR:")) error = line;
                }
            }
            await Task.WhenAll(Pump(p.StandardOutput), Pump(p.StandardError), p.WaitForExitAsync());
            if (stream != p) return;
            EndTools();
            stream = null;
            running = null;
            timer.Interval = TimeSpan.FromSeconds(4);
            if (session.RetryMirror(p.ExitCode, elapsed.Elapsed) && phone?.Serial == session.Serial && !Token.IsCancellationRequested)
            {
                SessionBar();
                Notify(error ?? "Universal Mirror failed to start.");
                Start(session with { Compatibility = true });
                Notify("Retrying Universal Mirror with H.264, 720p, 30 FPS and no audio.");
                return;
            }
            if (p.ExitCode == 2 && prefs.Reconnect && session.Recording == null)
            {
                pending = (session, identity);
                Notify("Connection lost. Waiting for the same phone…");
            }
            else Notify(p.ExitCode == 0 ? "Session ended." : error ?? $"scrcpy exited with code {p.ExitCode}. Check Diagnostics.");
            SessionBar();
        }
    }

    Border UniversalMirrorCard(string serial)
    {
        async Task Launch(bool viewOnly = false, bool compatibility = false)
        {
            int? api = null;
            try
            {
                var version = await adb.Shell(serial, "getprop ro.build.version.sdk", Token, 5);
                if (int.TryParse(version, out int value) && value > 0) api = value;
            }
            catch (Exception e) when (e is IOException or TimeoutException) { /* Let scrcpy detect support. */ }
            if (api is < 21) throw new NotSupportedException("Universal Mirror requires Android 5.0 or newer.");
            Start(new Session(serial, Mode.UniversalMirror) { AndroidApi = api, ViewOnly = viewOnly, Compatibility = compatibility });
        }
        return Card(Text("Universal Mirror", 18, ink, true),
            Text("Mirror Android phones and tablets from any brand. Enable USB debugging and authorize this PC. Android 5.0+ over USB · Android 11+ for wireless pairing and audio.", 14, muted),
            Row(RunBtn("Start Universal Mirror", () => Launch(), true),
                RunBtn("View only", () => Launch(viewOnly: true)),
                RunBtn("Compatibility", () => Launch(compatibility: true))),
            Text("View only disables remote control. Compatibility uses 720p H.264 at up to 30 FPS with software decoding and no audio.", 13, muted));
    }

    void Displays()
    {
        var ids = new ComboBox { Width = 130, ItemsSource = new[] { 0 }, SelectedIndex = 0 };
        display = 0;
        ids.SelectionChanged += (_,_) => display = ids.SelectedItem is int id ? id : 0;
        var details = Text("Display 0 is normally the phone. Scan after starting Wireless DeX.", 13, muted);
        var serial = Serial;
        int generation = view;
        if (phone!.Wireless)
        {
            if (linkStatus.Parent is Panel parent) parent.Children.Remove(linkStatus);
            linkStatus.Foreground = muted;
            UpdateLink();
            Add(Card(Text("Wi-Fi responsiveness", 17, ink, true), linkStatus,
                Text("Round trips measure ADB, not total screen delay. Test before launching. If the picture falls behind, restart with the new recommendation.", 13, muted),
                Row(RunBtn("Sample link", () => Probe(12)), Btn("Restart mirror", () => Start(new(serial, Mode.Mirror))))));
        }
        Add(Columns(
            Card(Text("Mirror phone", 18, ink, true), Text("View and control the existing phone screen.", 14, muted),
                Btn("Start mirror", () => Start(new(serial, Mode.Mirror)), true)),
            Card(Text("Android desktop", 18, ink, true), Text("Request a separate Android 17 desktop. One UI chooses the launcher.", 14, muted),
                Btn("Start desktop", () => Start(new(serial, Mode.Desktop)), true))),
            UniversalMirrorCard(serial),
            Card(Text("Samsung Wireless DeX", 18, ink, true),
                Text("1    In Projecting to this PC, install Wireless Display under Optional features if needed. Launch Wireless Display and leave it open.", 14, muted),
                Row(Btn("Projection settings", () => Open("ms-settings:project")),
                    Btn("Optional features", () => Open("ms-settings:optionalfeatures")),
                    Btn("Wireless Display", () => Open(@"shell:AppsFolder\Microsoft.PPIProjection_cw5n1h2txyewy!Microsoft.PPIProjection"))),
                Text("2    On your Galaxy, open DeX from Quick settings and choose this PC. Confirm the desktop appears in Windows. Requires a compatible Miracast receiver.", 14, muted),
                Text("3    Scan, select the new display, then start input only. Focus the scrcpy control window to send your mouse and keyboard. Use Capture display instead to try video and input together.", 14, muted),
                Row(RunBtn("Scan displays", async () =>
                {
                    var result = await adb.ListDisplays(serial, Token);
                    if (generation != view) return;
                    var found = Bridge.Displays(result);
                    ids.ItemsSource = found;
                    ids.SelectedIndex = 0;
                    details.Text = string.Join("\n", result.Split('\n').Where(x => x.Contains("--display-id")));
                    if (found.Length == 0) details.Text = result;
                }), ids, Btn("Input only", () => Start(new(serial, Mode.Control, display)), true),
                    Btn("Capture display", () => Start(new(serial, Mode.Display, display)))),
                details),
            Card(Text("Controls", 17, ink, true), Text($"Move to the top center of the video for Files and phone controls. Left Alt+C turns off the phone panel. Left Alt+Shift+C restores it. F11 toggles fullscreen. In capture mode tap {prefs.Modifier} to release the mouse.", 14, muted),
                Text("Drop files on the stream to send them. Use Files on the stream to drag phone files into Explorer.", 14, muted),
                Btn("Streaming preferences", () => Navigate("Settings"))));
    }

    void Apps()
    {
        var serial = Serial;
        var query = new TextBox();
        var list = new ListBox { Height = 315 };
        string[] packages = [];
        void Filter()
        {
            list.ItemsSource = packages.Where(x => x.Contains(query.Text, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(prefs.Favorites.Contains).ThenBy(x => x)
                .Select(x => prefs.Favorites.Contains(x) ? "★  " + x : x).ToArray();
            list.SelectedIndex = 0;
        }
        string Selected() => (list.SelectedItem as string)?.TrimStart('★',' ') ?? throw new IOException("Select an app.");
        query.TextChanged += (_,_) => Filter();
        void Launch() => Start(new(serial, Mode.App, Package: Selected()));
        list.MouseDoubleClick += (_,_) => _ = Guard(() => { Launch(); return Task.CompletedTask; });
        Add(Card(Text("Launch in a separate window", 18, ink, true),
            Text("Filter by package name. Starred apps appear first. Some apps cannot run on secondary displays.", 14, muted),
            query, list, Row(Btn("Open in window", Launch, true),
                RunBtn("Open on phone", async () => Notify(await adb.Shell(serial, $"monkey -p {Selected()} -c android.intent.category.LAUNCHER 1", Token))),
                Btn("Toggle favorite", () =>
                {
                    var name = Selected();
                    if (!prefs.Favorites.Remove(name)) prefs.Favorites.Add(name);
                    Save(); Filter();
                }))));
        _ = Guard(async () =>
        {
            var result = await adb.Shell(serial, "cmd package query-activities --brief --components -a android.intent.action.MAIN -c android.intent.category.LAUNCHER", Token);
            packages = DesktopNavigation.Packages(result);
            Filter();
        });
    }

    string CapturePath(string ext)
    {
        Directory.CreateDirectory(prefs.Captures);
        return Path.Combine(prefs.Captures, $"EasyDeX-{DateTime.Now:yyyyMMdd-HHmmss-fff}.{ext}");
    }
    void Captures()
    {
        Add(Card(Text("Capture the phone screen", 18, ink, true),
            Text("Recording opens a new mirror session. Close its window or press Stop to finish. Android may block protected video or audio.", 14, muted),
            Row(RunBtn("Screenshot", async () =>
            {
                using var data = new MemoryStream();
                await adb.Run(["-s", Serial, "exec-out", "screencap", "-p"], Token, binary: data);
                data.Position = 0;
                var image = new PngBitmapDecoder(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                var path = CapturePath("png");
                await File.WriteAllBytesAsync(path, data.ToArray(), Token);
                if (prefs.Clipboard) Clipboard.SetImage(image);
                Notify("Saved " + path);
            }, true),
            Btn("Record screen", () => Start(new(Serial, Mode.Record, Recording: CapturePath("mkv")))),
            Btn("Record audio", () => Start(new(Serial, Mode.Audio, Recording: CapturePath("mka"))))),
            Text(prefs.Captures, 13, muted), Btn("Open folder", () => { Directory.CreateDirectory(prefs.Captures); Open(prefs.Captures); })));
    }
    void ReadClipboard()
    {
        if (!prefs.History || !prefs.Clipboard || running == null) return;
        try
        {
            var value = Clipboard.GetText();
            if (value.Length is 0 or > 10000 || clips.FirstOrDefault() == value) return;
            clips.Remove(value); clips.Insert(0,value);
            if (clips.Count > 12) clips.RemoveAt(12);
            if (page == "Clipboard") history.Items.Refresh();
        }
        catch (System.Runtime.InteropServices.COMException) { }
    }
    readonly ListBox history = new() { Height = 180 };
    void Clipboards()
    {
        if (history.Parent is Panel panel) panel.Children.Remove(history);
        history.ItemsSource = clips;
        Add(Card(Text("Shared clipboard", 18, ink, true),
            Text("In scrcpy sessions, copy text on Android to bring it to Windows. Paste with Ctrl+V in the stream to send text back. Changing sync stops the current stream.", 14, muted),
            Toggle("Synchronize text", prefs.Clipboard, v => { prefs.Clipboard = v; Stop(); if (!v) clips.Clear(); history.Items.Refresh(); }),
            RunBtn("Send clipboard image to Downloads", async () =>
            {
                var image = Clipboard.GetImage() ?? throw new IOException("Copy an image on Windows first.");
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                var path = CapturePath("png");
                using (var file = File.Create(path)) png.Save(file);
                await QueuePaths([path], "/sdcard/Download");
            })),
            Card(Toggle("Remember the last 12 copied texts in memory during sessions", prefs.History, v =>
            { prefs.History = v; if (!v) clips.Clear(); history.Items.Refresh(); }),
                history, Row(Btn("Copy again", () => { if (history.SelectedItem is string s) Clipboard.SetText(s); }),
                    Btn("Clear", () => { clips.Clear(); history.Items.Refresh(); }))));
    }
}
