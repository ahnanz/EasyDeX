using System.Diagnostics;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace EasyDeX.Core;

public record PowerSample(string Wakefulness, string Reason)
{
    public static PowerSample Parse(string dump)
    {
        string Read(string key) => Regex.Match(dump, $@"(?im)^\s*{key}\s*=\s*([A-Za-z0-9_]+)").Groups[1].Value.ToLowerInvariant();
        return new(Read("mWakefulness"), Read("mLastSleepReason"));
    }

    public bool IsSideButtonSleepAfter(PowerSample? last) =>
        last?.Wakefulness == "awake" && Wakefulness is "asleep" or "dozing" &&
        Reason is "power_button" or "powerbutton" or "4";
}

// scrcpy 5.2 control-only server on display zero. The normal scrcpy stream
// and its display, keyboard, mouse and clipboard stay completely separate.
public sealed class PanelControl(Bridge bridge, string serial, Action<string> report)
{
    readonly Channel<bool> requests = Channel.CreateUnbounded<bool>();
    public void SetVisible(bool visible) => requests.Writer.TryWrite(visible);

    public async Task Run(bool watchButton, CancellationToken token)
    {
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(token);
        var ct = scope.Token;
        // Avoid starting another server for users who never request panel control.
        if (!watchButton) await requests.Reader.WaitToReadAsync(ct);
        var id = Random.Shared.Next(1, int.MaxValue).ToString("x8");
        var path = $"/data/local/tmp/easydex-panel-{id}.jar";
        var jar = Path.Combine(Path.GetDirectoryName(bridge.Scrcpy)!, "scrcpy-server");
        await bridge.Run(["-s", serial, "push", jar, path], ct);
        var command = $"CLASSPATH={path} app_process / com.genymobile.scrcpy.Server 5.2 scid={id} " +
            "video=false audio=false control=true tunnel_forward=true send_device_meta=false " +
            "send_dummy_byte=true clipboard_autosync=false power_on=false cleanup=true";
        using var server = Process.Start(Bridge.Command(bridge.Adb, ["-s", serial, "shell", "-T", command]))!;
        var errors = server.StandardError.ReadToEndAsync();
        try
        {
            using var client = await Connect(id, server, ct);
            var socket = client.GetStream();
            report(watchButton ? "Side-button monitor connected to phone display 0." : "Phone panel control connected.");
            bool dark = false;
            async Task Apply(bool visible)
            {
                // TYPE_SET_DISPLAY_POWER followed by the boolean state.
                await socket.WriteAsync(new byte[] { 10, visible ? (byte)1 : (byte)0 }, ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var expected = visible ? "on" : "off";
                while (true)
                {
                    var line = await server.StandardOutput.ReadLineAsync().WaitAsync(timeout.Token);
                    if (line == null) throw new IOException("Panel server exited.");
                    if (line.Contains("Device display turned " + expected)) break;
                }
                dark = !visible;
                report($"Phone panel {expected}. Desktop session unchanged.");
            }

            async Task Watch()
            {
                PowerSample? previous = null;
                const string poll = "while read tick; do dumpsys power | grep -E '^[[:space:]]*m(Wakefulness|LastSleepReason)='; echo END; done";
                var info = Bridge.Command(bridge.Adb, ["-s", serial, "shell", "-T", poll]);
                info.RedirectStandardInput = true;
                using var monitor = Process.Start(info)!;
                var stderr = monitor.StandardError.ReadToEndAsync();
                try
                {
                    monitor.StandardInput.NewLine = "\n";
                    while (!ct.IsCancellationRequested)
                    {
                        await monitor.StandardInput.WriteLineAsync("sample");
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromSeconds(5));
                        var lines = new List<string>();
                        while (await monitor.StandardOutput.ReadLineAsync().WaitAsync(timeout.Token) is string line && line != "END")
                            lines.Add(line);
                        var sample = PowerSample.Parse(string.Join('\n', lines));
                        if (sample.Wakefulness == "")
                        {
                            report("Power state unavailable. Use Left Alt+C for manual control.");
                            return;
                        }
                        if (sample.IsSideButtonSleepAfter(previous))
                        {
                            // Recover only a newly observed physical button sleep.
                            // Never dismiss a keyguard or change lock settings.
                            report($"Side button: {sample.Wakefulness}. Requesting wake.");
                            await bridge.Shell(serial, "input keyevent KEYCODE_WAKEUP", ct, 5);
                            await Task.Delay(300, ct);
                            SetVisible(dark);
                        }
                        else if (previous != sample && sample.Wakefulness != "awake")
                            report($"Phone: {sample.Wakefulness} ({sample.Reason}).");
                        previous = sample;
                        await Task.Delay(800, ct);
                    }
                }
                finally
                {
                    monitor.StandardInput.Close();
                    if (!monitor.HasExited) monitor.Kill();
                    await stderr;
                }
            }

            async Task MonitorSafely()
            {
                try { await Watch(); }
                catch (Exception e) when (!ct.IsCancellationRequested) { report("Side-button monitor stopped: " + e.Message); }
            }
            var watch = watchButton ? MonitorSafely() : Task.CompletedTask;
            try
            {
                await foreach (var state in requests.Reader.ReadAllAsync(ct)) await Apply(state);
            }
            finally
            {
                scope.Cancel();
                try { await watch; } catch (OperationCanceledException) { }
            }
        }
        finally
        {
            // Closing the socket runs scrcpy cleanup, including restoring panel power.
            try { await server.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (TimeoutException) { if (!server.HasExited) server.Kill(); }
            await errors;
        }
    }

    async Task<TcpClient> Connect(string id, Process process, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        while (!process.HasExited)
        {
            var client = new TcpClient { NoDelay = true };
            try
            {
                await client.ConnectAsync("127.0.0.1", 5037, ct);
                var stream = client.GetStream();
                var adb = new Sync(stream, ct);
                await adb.Connect("host:transport:" + serial);
                await adb.Connect("localabstract:scrcpy_" + id);
                var handshake = new byte[1];
                await stream.ReadExactlyAsync(handshake, ct);
                if (handshake[0] != 0) throw new IOException("Invalid scrcpy handshake.");
                return client;
            }
            catch (IOException) { client.Dispose(); await Task.Delay(175, ct); }
            catch { client.Dispose(); throw; }
        }
        throw new IOException("Could not start the scrcpy 5.2 panel helper. Check device diagnostics.");
    }
}
