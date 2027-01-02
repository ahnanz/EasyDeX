using System.Text.RegularExpressions;

namespace EasyDeX;

public partial class MainWindow
{
    // Pairing authenticates a host; it does not prove an ADB transport is connected.
    string universalMessage = "Connect a device to begin.";
    string? universalPairedEndpoint;

    async Task<string?> FindAndConnect(string pairingEndpoint, string result, CancellationToken token)
    {
        for (var i = 0; i < 8; i++)
        {
            var services = await adb.Run(["mdns", "services"], token, 5);
            var address = Pairing.FindConnection(services, pairingEndpoint, result);
            if (address != null)
            {
                var reply = await adb.Run(["connect", address], token, 10);
                if (reply.StartsWith("connected to", StringComparison.OrdinalIgnoreCase) ||
                    reply.StartsWith("already connected", StringComparison.OrdinalIgnoreCase)) return address;
            }
            await Task.Delay(1000, token);
        }
        return null;
    }

    void RememberUniversal(string endpoint)
    {
        endpoint = Bridge.Endpoint(endpoint);
        prefs.UniversalEndpoints.Remove(endpoint);
        prefs.UniversalEndpoints.Insert(0, endpoint);
        if (prefs.UniversalEndpoints.Count > 12) prefs.UniversalEndpoints.RemoveRange(12, prefs.UniversalEndpoints.Count - 12);
        Save();
    }

    async Task UniversalLaunch(Device device, bool viewOnly = false, bool compatibility = false)
    {
        var list = Device.Parse(await adb.Run(["devices", "-l"], Token));
        var selected = list.FirstOrDefault(d => d.Serial == device.Serial && d.State == "device")
            ?? throw new IOException("Device is no longer connected. Refresh the device list.");
        int? api = null;
        try
        {
            var version = await adb.Shell(selected.Serial, "getprop ro.build.version.sdk", Token, 5);
            if (int.TryParse(version, out var value) && value > 0) api = value;
        }
        catch (Exception e) when (e is IOException or TimeoutException) { }
        if (api is < 21) throw new NotSupportedException("Universal Mirror requires Android 5.0 or newer.");
        if (phone?.Serial != selected.Serial)
        {
            if (running != null && MessageBox.Show(this, "Stop the current session and switch devices?", "Switch device",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            devices = list;
            changing = true;
            Devices.ItemsSource = list;
            changing = false;
            SelectDevice(selected);
        }
        Start(new Session(selected.Serial, Mode.UniversalMirror)
        {
            AndroidApi = api, ViewOnly = viewOnly, Compatibility = compatibility,
            UniversalProfile = prefs.UniversalQuality,
            UniversalAudio = prefs.UniversalAudio,
            UniversalFullscreen = prefs.UniversalFullscreen
        });
    }

    void UniversalMirror()
    {
        var generation = view;
        var state = Text(universalMessage, 14, muted);
        var devicePanel = new StackPanel();
        var endpoint = new TextBox { MinWidth = 200, Text = universalPairedEndpoint ?? prefs.UniversalEndpoints.FirstOrDefault() ?? "" };
        async Task Scan()
        {
            var found = Device.Parse(await adb.Run(["devices", "-l"], Token));
            if (view != generation) return;
            devicePanel.Children.Clear();
            foreach (var device in found)
            {
                var d = device;
                var connected = d.State == "device";
                var status = connected ? "Connected" : d.State == "unauthorized" ? "Authorization required" : "Offline";
                var description = $"{status}  ·  {(d.Wireless ? "Wi-Fi" : "USB")}  ·  {d.Serial}";
                var buttons = Row(RunBtn("Start Mirror", () => UniversalLaunch(d), true),
                    RunBtn("View only", () => UniversalLaunch(d, viewOnly: true)),
                    RunBtn("Compatibility", () => UniversalLaunch(d, compatibility: true)));
                foreach (var button in buttons.Children.OfType<Button>()) button.IsEnabled = connected;
                var card = Card(Text(d.Model, 17, ink, true), Text(description, 13, connected ? accent : muted), buttons);
                card.Margin = new Thickness(0,0,0,10);
                devicePanel.Children.Add(card);
            }
            if (found.Length == 0)
                devicePanel.Children.Add(Card(Text("No connected devices", 16, ink, true),
                    Text("Connect with USB or pair and connect over Wi-Fi below, then refresh.", 13, muted)));
        }
        async Task Connect(string value)
        {
            var address = Bridge.Endpoint(value);
            var reply = await adb.Run(["connect", address], Token, 15);
            if (!reply.StartsWith("connected to", StringComparison.OrdinalIgnoreCase) &&
                !reply.StartsWith("already connected", StringComparison.OrdinalIgnoreCase))
                throw new IOException(reply);
            RememberUniversal(address);
            universalPairedEndpoint = address;
            universalMessage = "Connected. Choose the device below to start mirroring.";
            state.Text = universalMessage;
            await Scan();
            // Refresh the global device selector without changing an already selected phone.
            await Refresh();
        }
        var manualPairAddress = new TextBox { MinWidth = 200 };
        var code = new PasswordBox { Width = 110, MaxLength = 6 };
        Add(Card(Text("Universal Mirror", 21, ink, true),
                Text("Mirror Android phones and tablets without Samsung DeX. Select a connected device below; this does not change your Galaxy desktop settings.", 14, muted),
                state, Row(RunBtn("Refresh devices", Scan), Btn("USB setup", () => Navigate("Connect")))),
            devicePanel);
        if (!adb.Ready)
        {
            Add(Card(Text("Connection tools needed", 17, ink, true),
                Text("Install the verified connection tools before pairing or mirroring.", 14, muted),
                RunBtn("Set up EasyDeX", Install, true)));
            return;
        }
        Add(QrCard(address =>
            {
                if (address != null)
                {
                    RememberUniversal(address);
                    universalPairedEndpoint = address;
                    universalMessage = "Paired and connected. Choose your device above.";
                }
                else
                {
                    universalMessage = "Paired, but not connected. Enter the IP address and port from the main Wireless debugging screen below.";
                }
                state.Text = universalMessage;
                _ = Guard(Scan);
            }),
            Card(Text("Pair with a code", 17, ink, true),
                Text("Enter the pairing address and six-digit code shown in the pairing dialog. This is not the connection port.", 13, muted),
                Row(manualPairAddress, code, RunBtn("Pair", async () =>
                {
                    var pairingAddress = Bridge.Endpoint(manualPairAddress.Text);
                    if (!Regex.IsMatch(code.Password, "^[0-9]{6}$")) throw new ArgumentException("Enter the six-digit pairing code.");
                    var pin = code.Password;
                    code.Clear();
                    var reply = await adb.Run(["pair", pairingAddress], Token, 45, pin);
                    if (!reply.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Pairing was not confirmed. Check the pairing address and code.");
                    universalMessage = "Paired. Looking for the separate connection port…";
                    state.Text = universalMessage;
                    string? connected = null;
                    try { connected = await FindAndConnect(pairingAddress, reply, Token); }
                    catch (Exception e) when (e is IOException or TimeoutException) { }
                    if (connected != null) await Connect(connected);
                    else
                    {
                        universalMessage = "Paired, but not connected. Enter the address from the main Wireless debugging screen below.";
                        state.Text = universalMessage;
                        await Scan();
                    }
                }, true))),
            Card(Text("Connect a paired device", 17, ink, true),
                Text("Use IP address & port on the main Wireless debugging screen, not the pairing dialog. Ports can change after reconnecting.", 13, muted),
                Row(endpoint, RunBtn("Connect", () => Connect(endpoint.Text), true)),
                Text(prefs.UniversalEndpoints.Count == 0 ? "No saved connection addresses." : "Saved addresses", 13, muted),
                Row(prefs.UniversalEndpoints.Select(address =>
                    (UIElement)RunBtn(address, () => Connect(address))).ToArray())),
            Card(Text("Mirror settings", 17, ink, true),
                Text("These settings apply only to Universal Mirror. Compatibility always uses H.264, 720p, 30 FPS and no audio.", 13, muted),
                Row(Choice(Profile.Presets.Select(p => p.Name).Append("Custom"), prefs.UniversalQuality.Name, value =>
                {
                    if (value == "Custom") return;
                    prefs.UniversalQuality = Profile.Presets.First(p => p.Name == value);
                    Save();
                    Navigate("Universal Mirror");
                }),
                Toggle("Forward audio (Android 11+)", prefs.UniversalAudio, value => prefs.UniversalAudio = value),
                Toggle("Start fullscreen", prefs.UniversalFullscreen, value => prefs.UniversalFullscreen = value)),
                Row(Stack(Text("Video width", 12, muted),
                    Choice(["1280", "1600", "1920", "2560"], prefs.UniversalQuality.Size.ToString(), value =>
                    { prefs.UniversalQuality = prefs.UniversalQuality with { Name = "Custom", Size = int.Parse(value) }; Save(); })),
                    Stack(Text("Frame rate", 12, muted),
                    Choice(["30", "60", "90", "120"], prefs.UniversalQuality.Fps.ToString(), value =>
                    { prefs.UniversalQuality = prefs.UniversalQuality with { Name = "Custom", Fps = int.Parse(value) }; Save(); })),
                    Stack(Text("Bitrate · Mbps", 12, muted),
                    Choice(["4", "8", "12", "16", "24"], prefs.UniversalQuality.Mbps.ToString(), value =>
                    { prefs.UniversalQuality = prefs.UniversalQuality with { Name = "Custom", Mbps = int.Parse(value) }; Save(); })))),
            Card(Text("Xiaomi / HyperOS help", 17, ink, true),
                Text("Enable USB debugging and Wireless debugging in Developer options. Approve the PC prompt on the phone. If mirroring connects but touch or typing does not work, check for a separate USB debugging (Security settings) option; availability and requirements vary by device. Do not disable security protections.", 13, muted),
                Text("If discovery fails, connect using the main Wireless debugging address above. Both devices must be on a network that permits device-to-device connections.", 13, muted)));
        _ = Guard(Scan);
    }
}
