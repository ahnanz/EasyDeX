using System.Diagnostics;
using System.Net.Sockets;

namespace EasyDeX.Core;

// Time a round trip on an already-open ADB channel, excluding process launch,
// authentication and the phone's battery and storage queries.
public sealed class LinkMonitor : IDisposable
{
    readonly TcpClient client = new() { NoDelay = true };
    readonly Queue<double> samples = new();
    public LinkStats Stats => LinkStats.From(samples);

    public async Task Sample(string serial, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var ct = timeout.Token;
        if (!client.Connected)
        {
            await client.ConnectAsync("127.0.0.1", 5037, ct);
            var adb = new Sync(client.GetStream(), ct);
            await adb.Connect("host:transport:" + serial);
            await adb.Connect("shell,raw:while read line; do echo x; done");
        }
        var stream = client.GetStream();
        byte[] reply = new byte[2];
        var watch = Stopwatch.StartNew();
        await stream.WriteAsync("p\n"u8.ToArray(), ct);
        await stream.ReadExactlyAsync(reply, ct);
        if (!reply.AsSpan().SequenceEqual("x\n"u8)) throw new IOException("Unexpected link probe response.");
        samples.Enqueue(watch.Elapsed.TotalMilliseconds);
        if (samples.Count > 12) samples.Dequeue();
    }
    public void Dispose() => client.Dispose();
}

public record LinkStats(double Median, double P90, int Count)
{
    public static LinkStats From(IEnumerable<double> measurements)
    {
        var a = measurements.Order().ToArray();
        return a.Length == 0 ? new(0,0,0) : new(a[a.Length / 2], a[(int)Math.Ceiling(a.Length * .9) - 1], a.Length);
    }
    public Profile Recommended => Count < 3 ? Responsive :
        Median >= 30 || P90 >= 65 ? Constrained :
        Median >= 14 || P90 >= 28 ? Responsive : Clear;
    public static readonly Profile Clear = new("Wi-Fi · Clear", 1920, 60, 8);
    public static readonly Profile Responsive = new("Wi-Fi · Responsive", 1600, 60, 6);
    public static readonly Profile Constrained = new("Wi-Fi · Congested", 1280, 60, 4);
    public int TransferLimit => Count >= 6 && Median >= 45 && P90 >= 80 ? 2 * 1024 * 1024 :
        Count >= 6 && Median >= 25 && P90 >= 50 ? 6 * 1024 * 1024 : 0;

    public int LimitFor(Settings settings, Mode? session, bool wireless) => settings.TransferMode switch
    {
        "Custom" => Math.Clamp(settings.CustomKiB, 64, 524288) * 1024,
        "Adaptive" when wireless && session is Mode.Mirror or Mode.UniversalMirror or Mode.Desktop or Mode.Display or Mode.Record or Mode.App => TransferLimit,
        _ => 0
    };
    public override string ToString() => Count == 0 ? "No samples" : $"{Median:0.#} ms median  ·  {P90:0.#} ms p90";
}

// Pace one block at a time, never accumulating credit while paused or idle.
internal class Pacer(Func<int>? limit)
{
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    double debtMs;
    public async ValueTask Wait(int bytes, CancellationToken token)
    {
        var rate = limit?.Invoke() ?? 0;
        if (rate <= 0) { debtMs = 0; elapsed.Restart(); return; }
        debtMs = Math.Max(0, debtMs + 1000d * bytes / rate - elapsed.Elapsed.TotalMilliseconds);
        elapsed.Restart();
        if (debtMs >= 3) await Task.Delay((int)debtMs, token);
    }
}
