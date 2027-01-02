using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace EasyDeX;

public partial class MainWindow
{
    const string Release = "https://github.com/Genymobile/scrcpy/releases/download/v5.2/scrcpy-win64-v5.2.zip";
    const string Digest = "f5f70ed1f7fa09577f1b6d79743623bfd52f325c5e4d3c37eec6771d8234e0fa";
    readonly TextBlock battery = new(), space = new(), latency = new(), system = new();
    bool refreshing, installing;
    DateTime nextConnect;
    LinkMonitor? probe;
    LinkStats link = new(0,0,0);
    volatile int transferLimit;
    bool sampling;
    DateTime nextMetrics;
    readonly TextBlock linkStatus = new() { TextWrapping = TextWrapping.Wrap };

    void UpdateLink()
    {
        transferLimit = link.LimitFor(prefs, running?.Mode, phone?.Wireless == true);
        latency.Text = link.Count == 0 ? "—" : $"{link.Median:0.#} ms";
        linkStatus.Text = $"{link}   ·   Next Wi-Fi video limit: " +
            (prefs.Adaptive ? $"{link.Recommended.Size}px / 60 FPS / {link.Recommended.Mbps} Mbps" : prefs.Quality.Name) +
            (transferLimit > 0 ? $"\nTransfer ceiling: {Entry.Size(transferLimit)}/s" : "");
    }

    async Task Probe(int count = 1)
    {
        if (sampling || phone == null) return;
        sampling = true;
        var serial = Serial;
        var current = probe ??= new();
        try
        {
            for (int i = 0; i < count && current == probe; i++)
            {
                await current.Sample(serial, Token);
                if (current != probe) return;
                link = current.Stats;
                UpdateLink();
                if (i + 1 < count) await Task.Delay(120, Token);
            }
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or
            OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            if (current == probe)
            {
                current.Dispose();
                probe = null;
                link = new(0,0,0);
                UpdateLink();
            }
        }
        finally { sampling = false; }
    }
    Device[] devices = [];
    string? identity;

    async Task Install()
    {
        if (installing) return;
        installing = true;
        var work = Directory.CreateDirectory(Path.Combine(Home, Guid.NewGuid().ToString("N")));
        try
        {
            Notify("Downloading scrcpy 5.2 and ADB from Genymobile…");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            var zip = await http.GetByteArrayAsync(Release, Token);
            if (!Convert.ToHexString(SHA256.HashData(zip)).Equals(Digest, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The tools archive failed its SHA-256 check.");
            ZipFile.ExtractToDirectory(new MemoryStream(zip), work.FullName);
            var folder = Path.Combine(work.FullName, Path.GetFileName(Tools));
            if (!new Bridge(folder).Ready) throw new IOException("Incomplete scrcpy archive.");
            if (Directory.Exists(Tools)) Directory.Move(Tools, Tools + ".old-" + Guid.NewGuid().ToString("N"));
            Directory.Move(folder, Tools);
            Notify("Tools verified. Connect your phone via USB or Wi-Fi.");
            Navigate("Connect");
        }
        finally { installing = false; work.Delete(true); }
        await Refresh();
    }

    Border Hero()
    {
        bool connected = phone != null;
        var action = connected ? Btn("Start Android Desktop   →", () => Start(new(Serial, Mode.Desktop)))
            : adb.Ready ? Btn("Connect a device   →", () => Navigate("Connect"))
            : RunBtn("Set up EasyDeX   →", Install);
        action.Background = Brushes.White;
        action.Foreground = Paint("#1743B1");
        var mirror = Btn("Start mirroring", () => Start(new(Serial, Mode.Mirror)), true);
        var info = Stack(Text(connected ? "●   CONNECTED    /    " + (phone!.Wireless ? "WI-FI" : "USB") : "EASYDEX    /    NANZLAB",
                12, Paint("#BCEEFF"), true),
            Text(phone?.Model ?? "Your Galaxy on Windows", 25, Brushes.White, true),
            Text(connected ? "Mirror, control and move files from here." : "Connect over USB or Wi-Fi to get started.", 14, Paint("#E6EFFF")),
            connected ? Row(action, mirror) : action);
        info.VerticalAlignment = VerticalAlignment.Center;
        return new Border {
            CornerRadius = new CornerRadius(19), Padding = new Thickness(26,18,4,18),
            Background = new LinearGradientBrush(Color.FromRgb(22,46,130), Color.FromRgb(38,111,244), 20),
            Child = Columns(info, new Artwork())
        };
    }
    void Dashboard()
    {
        Add(Hero());
        if (phone != null)
        {
            Border Stat(string label, TextBlock value)
            {
                // Detach from the previous dashboard before reusing live metrics.
                if (value.Parent is Panel p) p.Children.Remove(value);
                value.FontSize = 19; value.FontWeight = FontWeights.SemiBold; value.Foreground = ink;
                return Card(Text(label, 13, muted), value);
            }
            Add(Columns(Stat("Battery · temperature", battery), Stat("Free storage", space), Stat("ADB round trip", latency)));
        }
        Border Quick(string glyph, string title, string detail, string destination)
        {
            var icon = Text(glyph, 24, accent);
            icon.FontFamily = new FontFamily("Segoe Fluent Icons");
            var button = Btn(title + "   ›", () => Navigate(destination));
            button.Padding = new Thickness(0);
            button.Background = Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            return Card(icon, button, Text(detail, 13, muted));
        }
        Add(Text("Quick actions", 18, ink, true), Columns(
            Quick("\uE7F4", "Displays", "Wireless DeX & desktop", "Displays"),
            Quick("\uE8B7", "EasyTransfer", "Send and receive files", "EasyTransfer"),
            Quick("\uE71D", "Apps", "Launch an Android app", "Apps")));
        Add(Card(Text("Recent transfers", 17, ink, true), Text(Recent(), 14, muted)));
    }

    void Setup()
    {
        if (adb.Ready) Add(QrCard());
        if (!adb.Ready)
        {
            Add(Hero(), Card(Text("1    Install connection tools", 17, ink, true),
                Text("Set up EasyDeX downloads scrcpy 5.2 for Windows x64, including ADB, from GitHub and verifies its SHA-256 checksum.", 14, muted),
                Btn("View upstream release", () => Open("https://github.com/Genymobile/scrcpy/releases/tag/v5.2"))));
        }
        Add(Card(Text("USB   /   Plug in and authorize", 17, ink, true),
            Text("On the phone, open Settings → About phone → Software information. Tap Build number seven times. In Developer options, enable USB debugging. Connect a data cable, unlock the phone and approve this PC.", 14, muted)));
        if (!adb.Ready) return;
        var pairing = new TextBox { MinWidth = 195 };
        var code = new PasswordBox { Width = 115, MaxLength = 6 };
        var endpoint = new TextBox { MinWidth = 195, Text = prefs.LastEndpoint ?? "" };
        Add(Card(Text("Wi-Fi   /   Pair once", 17, ink, true),
            Text("Join the same network. In Developer options → Wireless debugging, tap Pair device with pairing code. Enter the IP:port and six digits from that dialog.", 14, muted),
            Row(Stack(Text("Pairing IP:port", 12, muted), pairing), Stack(Text("Pairing code", 12, muted), code)),
            RunBtn("Pair device", async () =>
            {
                if (!Regex.IsMatch(code.Password, "^[0-9]{6}$")) throw new ArgumentException("Enter the six-digit code.");
                var pin = code.Password;
                code.Clear();
                var result = await adb.Run(["pair", Bridge.Endpoint(pairing.Text)], Token, 45, pin);
                if (result.Contains("Successfully paired")) PairingComplete(false);
                else Notify("Pairing failed. Check the pairing port and code.");
            }, true)),
            Card(Text("Wi-Fi   /   Connect", 17, ink, true),
                Text("If the phone didn't appear automatically, use IP address & port from the main Wireless debugging screen. This port is different from the pairing port.", 14, muted),
                Row(endpoint, RunBtn("Connect", async () =>
                {
                    var address = Bridge.Endpoint(endpoint.Text);
                    var result = await adb.Run(["connect", address], Token);
                    if (result.StartsWith("connected to") || result.StartsWith("already connected"))
                    { prefs.LastEndpoint = address; Save(); }
                    Notify(result);
                    await Refresh();
                }, true), RunBtn("Disconnect", async () =>
                {
                    var address = Bridge.Endpoint(endpoint.Text);
                    prefs.LastEndpoint = null; Save();
                    Stop();
                    Notify(await adb.Run(["disconnect", address], Token));
                    await Refresh();
                }))),
            Row(RunBtn("Refresh devices", Refresh), Btn("Open dashboard", () => Navigate("Home"))));
    }

    void SelectDevice(Device? d)
    {
        Stop();
        probe?.Dispose();
        probe = null;
        link = new(0,0,0);
        nextMetrics = DateTime.MinValue;
        identity = null;
        phone = d?.State == "device" ? d : null;
        changing = true;
        Devices.SelectedItem = d;
        changing = false;
        battery.Text = space.Text = latency.Text = system.Text = "—";
        Notify(phone != null ? "Connected to " + phone.Model : d?.State == "unauthorized" ?
            "Unlock the phone and approve USB debugging." : "Waiting for an authorized device…");
        if (qrSession == null || page is not ("Connect" or "Universal Mirror")) Navigate(page);
        _ = Guard(() => Probe(5));
    }

    async Task Refresh()
    {
        if (refreshing || !adb.Ready || installing) return;
        refreshing = true;
        try
        {
            var list = Device.Parse(await adb.Run(["devices", "-l"], Token));
            if (!devices.SequenceEqual(list) || Devices.ItemsSource == null)
            {
                devices = list;
                var current = list.FirstOrDefault(d => d == phone);
                changing = true;
                Devices.ItemsSource = list;
                Devices.ToolTip = list.Length == 0 ? "No device connected" : "Active connection";
                Devices.SelectedItem = current ?? list.FirstOrDefault();
                changing = false;
                if (current == null || prefs.Switch && phone?.Wireless == true && list.Any(d => !d.Wireless))
                {
                    var replacement = current ?? list.FirstOrDefault();
                    if (identity != null && (prefs.Switch || pending != null))
                    {
                        foreach (var candidate in list.Where(d => d.State == "device"))
                        {
                            if (await adb.Shell(candidate.Serial, "getprop ro.serialno", Token) != identity) continue;
                            replacement = candidate;
                            break;
                        }
                    }
                    if (replacement != phone && phone != null && prefs.Reconnect && running?.Recording == null && running != null)
                        pending = (running, identity);
                    var resume = pending;
                    if (replacement != phone) SelectDevice(replacement);
                    pending = resume;
                    SessionBar();
                }
            }
            if (prefs.Reconnect && prefs.LastEndpoint is string endpoint && DateTime.UtcNow > nextConnect &&
                !list.Any(d => d.Wireless && d.State == "device"))
            {
                nextConnect = DateTime.UtcNow.AddSeconds(30);
                await adb.Run(["connect", Bridge.Endpoint(endpoint)], Token, 10);
            }
            if (phone == null || (DateTime.UtcNow < nextMetrics && pending == null)) return;
            var selected = phone;
            var raw = await adb.Shell(selected.Serial, "getprop ro.serialno; getprop ro.build.version.release; dumpsys battery; df -k /sdcard | tail -1", Token);
            if (selected != phone) return;
            nextMetrics = DateTime.UtcNow.AddSeconds(running == null ? 12 : 30);
            var lines = raw.Split('\n');
            if (lines.Length < 3) return;
            identity = lines[0] is "" or "unknown" ? null : lines[0];
            system.Text = $"{phone.Model}   ·   Android {lines[1]}   ·   {(phone.Wireless ? "Wi-Fi" : "USB")}";
            string Field(string key) => Regex.Match(raw, $@"(?m)^\s*{key}: (-?\d+)").Groups[1].Value;
            battery.Text = Field("level") + "%" + (Field("status") == "2" ? " ⚡" : "") +
                (int.TryParse(Field("temperature"), out var t) ? $"   {t / 10d:0.#} °C" : "");
            var df = lines[^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (df.Length > 3 && long.TryParse(df[3], out long kb)) space.Text = Entry.Size(kb * 1024);
            if (pending is { } last && running == null && prefs.Reconnect &&
                (last.Session.Serial == Serial || identity != null && identity == last.Id && prefs.Switch))
            {
                pending = null;
                if (last.Session.Display == 0) Start(last.Session with { Serial = Serial });
                else Notify("Connection restored. Scan for the current DeX display ID.");
            }
        }
        finally { refreshing = false; }
    }
}
