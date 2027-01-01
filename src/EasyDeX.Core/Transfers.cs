using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EasyDeX.Core;

public sealed class TransferMeter
{
    readonly Queue<(long Time, long Bytes)> samples = new();

    public (long Rate, TimeSpan? Remaining) Measure(long milliseconds, long bytes, long total)
    {
        if (bytes == 0) samples.Clear();
        while (samples.Count != 0 && milliseconds - samples.Peek().Time > 2000) samples.Dequeue();
        samples.Enqueue((milliseconds, bytes));
        var first = samples.Peek();
        var rate = (long)((bytes - first.Bytes) * 1000d / Math.Max(1, milliseconds - first.Time));
        return (rate, rate > 0 && total > bytes ? TimeSpan.FromSeconds((total - bytes) / (double)rate) : null);
    }
}

public record Entry(string Name, bool Folder, long Bytes)
{
    public string SizeLabel => Folder ? "" : Size(Bytes);
    public string Kind => Folder ? "Folder" : Path.GetExtension(Name).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif" or ".heic" => "Image",
        ".mp4" or ".mkv" or ".mov" or ".wmv" => "Video",
        ".mp3" or ".wav" or ".flac" or ".m4a" => "Audio",
        ".zip" or ".rar" or ".7z" => "Archive",
        _ => "File"
    };
    public override string ToString() => Folder ? $"▸   {Name}" : $"     {Name}    ·    {Size(Bytes)}";
    public static string Size(long n) => n switch {
        >= 1073741824 => $"{n / 1073741824d:0.0} GB",
        >= 1048576 => $"{n / 1048576d:0.0} MB",
        >= 1024 => $"{n / 1024d:0.0} KB",
        _ => $"{n} B"
    };
}

public static class Paths
{
    public static string Quote(string path)
    {
        if (path != "/sdcard" && !path.StartsWith("/sdcard/", StringComparison.Ordinal)
            || path.Split('/').Any(p => p is ".." or ".") || path.Any(char.IsControl))
            throw new ArgumentException("Expected a path inside Android shared storage.");
        return "'" + path.Replace("'", "'\\''") + "'";
    }

    public static string Leaf(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.EndsWith('.') || name.EndsWith(' ')
            || name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))
            || Regex.IsMatch(name, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase))
            throw new ArgumentException($"Unsupported file name: {name}");
        return name;
    }

    public static string Unique(string name, int n) =>
        n == 0 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
}

// One ADB sync v1 stream per file, addressed to a specific authorized transport.
internal class Sync(Stream stream, CancellationToken token)
{
    async Task<byte[]> Read(int count)
    {
        if (count is < 0 or > 65536) throw new IOException("Invalid ADB packet length.");
        var data = new byte[count];
        await stream.ReadExactlyAsync(data, token);
        return data;
    }

    internal async Task Connect(string command)
    {
        var data = Encoding.UTF8.GetBytes(command);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"{data.Length:X4}"), token);
        await stream.WriteAsync(data, token);
        if (Encoding.ASCII.GetString(await Read(4)) != "OKAY")
        {
            var length = Convert.ToInt32(Encoding.ASCII.GetString(await Read(4)), 16);
            throw new IOException(Encoding.UTF8.GetString(await Read(length)));
        }
    }

    async Task Header(string id, int n)
    {
        byte[] data = new byte[8];
        Encoding.ASCII.GetBytes(id, data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), n);
        await stream.WriteAsync(data, token);
    }

    async Task<int> Response(string expected)
    {
        var packet = await Read(8);
        var code = Encoding.ASCII.GetString(packet, 0, 4);
        var length = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4));
        if (code == "FAIL") throw new IOException(Encoding.UTF8.GetString(await Read(length)));
        if (code == "DONE" && expected == "DATA") return -1;
        if (code != expected) throw new IOException($"Unexpected ADB response: {code}");
        return length;
    }

    public async Task Copy(string serial, string remote, Stream local, bool upload, Action<long> progress, Func<bool> paused,
        Func<int>? limit = null, IncrementalHash? digest = null)
    {
        await Connect("host:transport:" + serial);
        await Connect("sync:");
        var path = Encoding.UTF8.GetBytes(upload ? remote + ",33204" : remote);
        await Header(upload ? "SEND" : "RECV", path.Length);
        await stream.WriteAsync(path, token);
        // Send each DATA header and payload in a single socket write.
        byte[] data = new byte[65536 + 8];
        if (upload) "DATA"u8.CopyTo(data);
        var pacer = new Pacer(limit);
        long bytes = 0;
        while (true)
        {
            while (paused()) await Task.Delay(150, token);
            int n;
            if (upload)
            {
                n = await local.ReadAsync(data.AsMemory(8, limit?.Invoke() is > 0 and < 1048576 ? 16384 : 65536), token);
                if (n == 0) break;
                digest?.AppendData(data, 8, n);
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), n);
                await stream.WriteAsync(data.AsMemory(0, n + 8), token);
            }
            else
            {
                n = await Response("DATA");
                if (n == -1) break;
                if (n is <= 0 or > 65536) throw new IOException("Invalid ADB data length.");
                for (int offset = 0; offset < n;)
                {
                    var length = Math.Min(n - offset, limit?.Invoke() > 0 ? 16384 : data.Length);
                    var block = data.AsMemory(offset, length);
                    await stream.ReadExactlyAsync(block, token);
                    await local.WriteAsync(block, token);
                    await pacer.Wait(length, token);
                    offset += length;
                }
            }
            if (upload) await pacer.Wait(n, token);
            progress(bytes += n);
        }
        if (upload)
        {
            await Header("DONE", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            await Response("OKAY");
        }
    }
}

public class Transfers(Bridge adb, string serial, CancellationToken token, Func<int>? limit = null, Action<Entry>? verifying = null)
{
    public async Task<Entry[]> List(string folder)
    {
        // NUL framing keeps spaces, tabs and shell punctuation out of the protocol.
        var command = $"cd {Paths.Quote(folder)} || exit 1; " +
            """for f in * .[!.]* ..?*; do [ -L "$f" ] && continue; if [ -d "$f" ]; then printf 'd\0%s\0' "$f"; elif [ -f "$f" ]; then printf '%s\0%s\0' "$(stat -c %s "./$f")" "$f"; fi; done""";
        var fields = (await adb.Shell(serial, command, token, 120)).Split('\0');
        var entries = new List<Entry>();
        for (int i = 0; i + 1 < fields.Length; i += 2)
            entries.Add(new(fields[i+1], fields[i] == "d", long.TryParse(fields[i], out long n) ? n : 0));
        return entries.OrderByDescending(x => x.Folder).ThenBy(x => x.Name).ToArray();
    }

    public async Task Copy(string local, string remote, Entry item, bool upload,
        Action<Entry,long> progress, Func<bool> paused, int depth = 0, bool cut = false)
    {
        token.ThrowIfCancellationRequested();
        if (depth > 64) throw new IOException("Folder nesting limit reached.");
        var name = Paths.Leaf(item.Name);
        var pc = Path.Combine(local, name);
        var phone = remote + "/" + name;
        Paths.Quote(phone);
        if (upload && File.GetAttributes(pc).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Linked files and directories are not supported.");
        for (var i = 1; ; i++)
        {
            if (upload)
            {
                if (await adb.Shell(serial, $"if [ -e {Paths.Quote(phone)} ]; then echo yes; fi", token) != "yes") break;
                phone = remote + "/" + Paths.Unique(name, i);
            }
            else
            {
                if (!Path.Exists(pc)) break;
                pc = Path.Combine(local, Paths.Unique(name, i));
            }
        }
        if (item.Folder)
        {
            if (upload) await adb.Shell(serial, $"mkdir {Paths.Quote(phone)}", token);
            else Directory.CreateDirectory(pc);
            var children = upload ? Local(pc) : await List(phone);
            foreach (var child in children)
                await Copy(pc, phone, child, upload, progress, paused, depth + 1);
            return;
        }
        var temp = ".easy-" + Guid.NewGuid().ToString("N") + ".part";
        var target = upload ? remote + "/" + temp : phone;
        var source = upload ? pc : Path.Combine(local, temp);
        var quoted = Paths.Quote(target);
        progress(item, 0);
        var published = false;
        try
        {
            using var client = new TcpClient { NoDelay = true, SendBufferSize = 1048576, ReceiveBufferSize = 1048576 };
            await client.ConnectAsync("127.0.0.1", 5037, token);
            using var uploadHash = upload ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
            await using (var file = new FileStream(source, upload ? FileMode.Open : FileMode.CreateNew,
                upload ? FileAccess.Read : FileAccess.Write, upload ? FileShare.Read : FileShare.None,
                256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await new Sync(client.GetStream(), token).Copy(serial, target, file, upload, n => progress(item,n), paused, limit, uploadHash);
            verifying?.Invoke(item);
            string digest;
            var hash = adb.Shell(serial, $"sha256sum < {quoted}", token, 3600);
            if (uploadHash != null) digest = Convert.ToHexString(uploadHash.GetHashAndReset());
            else
            {
                await using var file = File.OpenRead(source);
                var localHash = SHA256.HashDataAsync(file, token).AsTask();
                await Task.WhenAll(hash, localHash);
                digest = Convert.ToHexString(await localHash);
            }
            if (!string.Equals(digest, (await hash).Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                throw new IOException("File verification failed. Please retry.");
            if (upload)
                await adb.Shell(serial, $"[ ! -e {Paths.Quote(phone)} ] && mv -n {quoted} {Paths.Quote(phone)} && [ ! -e {quoted} ]", token);
            else File.Move(source, pc);
            published = true;
            if (cut)
            {
                token.ThrowIfCancellationRequested();
                if (upload)
                {
                    using var original = File.Open(pc, FileMode.Open, FileAccess.Read, FileShare.Delete);
                    if (Convert.ToHexString(await SHA256.HashDataAsync(original, token)) != digest)
                        throw new IOException("Original changed. Both copies kept.");
                    File.Delete(pc);
                }
                else
                {
                    var expected = digest.ToLowerInvariant();
                    await adb.Shell(serial, $"actual=$(sha256sum < {quoted}) && [ \"${{actual%% *}}\" = '{expected}' ] && rm {quoted}", token, 3600);
                }
            }
        }
        finally
        {
            if (!published && upload)
            {
                try { await adb.Shell(serial, $"rm -f {quoted}", seconds: 5); } catch (IOException) { } catch (TimeoutException) { }
            }
            else if (!published) File.Delete(source);
        }
    }

    public static Entry[] Local(string folder) => new DirectoryInfo(folder).GetFileSystemInfos()
        .Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
        .Select(f => new Entry(f.Name, f is DirectoryInfo, f is FileInfo file ? file.Length : 0))
        .OrderByDescending(x => x.Folder).ThenBy(x => x.Name).ToArray();
}
