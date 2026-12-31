using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace EasyDeX.Core;

public record Device(string Serial, string Model, string State, bool Wireless)
{
    public override string ToString() => $"{Model}  ·  {(Wireless ? "Wi-Fi" : "USB")}  ·  {Serial}  {(State == "device" ? "" : State)}";

    public static Device[] Parse(string output) => output.Split('\n')
        .Select(s => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        .Where(a => a.Length >= 2 && a[1] is "device" or "unauthorized" or "offline")
        .Select(a => new Device(a[0], a.FirstOrDefault(x => x.StartsWith("model:"))?[6..].Replace('_', ' ') ?? "Android",
            a[1], a[0].Contains(':') || a[0].Contains("_adb-tls-connect.")))
        .OrderBy(d => d.State != "device").ThenBy(d => d.Wireless).ToArray();
}

public class Bridge(string folder)
{
    public string Adb => Path.Combine(folder, "adb.exe");
    public string Scrcpy => Path.Combine(folder, "scrcpy.exe");
    public bool Ready => File.Exists(Adb) && File.Exists(Scrcpy);

    public static string Endpoint(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var ip)
            || ip.AddressFamily != AddressFamily.InterNetwork || parts[0] != ip.ToString()
            || !ushort.TryParse(parts[1], out var port) || port == 0)
            throw new ArgumentException("Enter the phone's IPv4 address and port, e.g. 192.168.1.3:37001.");
        return $"{ip}:{port}";
    }

    public static ProcessStartInfo Command(string path, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(path)!
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    public async Task<string> Run(string[] args, CancellationToken token = default,
        int seconds = 20, string? input = null, Stream? binary = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        var info = Command(Adb, args);
        info.RedirectStandardInput = true;
        using var p = Process.Start(info) ?? throw new IOException("Could not start adb.");
        using var registration = timeout.Token.Register(() =>
        {
            try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { }
        });
        var err = p.StandardError.ReadToEndAsync();
        var text = binary == null ? p.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        var bytes = binary == null ? Task.CompletedTask : p.StandardOutput.BaseStream.CopyToAsync(binary);
        if (input != null) await p.StandardInput.WriteLineAsync(input);
        p.StandardInput.Close();
        await p.WaitForExitAsync();
        await bytes;
        var output = (await text).TrimEnd('\r', '\n');
        var error = await err;
        token.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested) throw new TimeoutException("Phone did not respond. Check the connection.");
        if (p.ExitCode != 0) throw new IOException((error + " " + output).Trim());
        return output;
    }

    public Task<string> Shell(string serial, string command, CancellationToken token = default, int seconds = 20) =>
        Run(["-s", serial, "shell", "-T", command], token, seconds);

    public static int[] Displays(string raw) => Regex.Matches(raw, @"--display-id=(\d+)")
        .Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToArray();

    public async Task<string> ListDisplays(string serial, CancellationToken token)
    {
        using var p = Process.Start(Command(Scrcpy, ["-s", serial, "--list-displays"]))!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var output = p.StandardOutput.ReadToEndAsync();
        var err = p.StandardError.ReadToEndAsync();
        try { await p.WaitForExitAsync(timeout.Token); }
        finally { if (!p.HasExited) p.Kill(); }
        var result = await output + await err;
        if (p.ExitCode != 0) throw new IOException(result);
        return result;
    }
}
