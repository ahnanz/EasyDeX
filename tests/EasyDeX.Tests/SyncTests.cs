using System.Text;
using EasyDeX.Core;
using Xunit;

public class SyncTests
{
    // Simulate an ADB server fragmenting packets on the wire.
    sealed class Peer(byte[] responses) : MemoryStream(responses)
    {
        public MemoryStream Requests { get; } = new();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => Requests.WriteAsync(buffer, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], cancellationToken);
    }

    [Fact]
    public async Task WirelessPacingKeepsDataIntactAcrossPartialReads()
    {
        byte[] data = new byte[33417];
        new Random(123).NextBytes(data);
        var response = "OKAYOKAYDATA"u8.ToArray().Concat(BitConverter.GetBytes(data.Length))
            .Concat(data).Concat("DONE\0\0\0\0"u8.ToArray()).ToArray();
        using var output = new MemoryStream();
        int requests = 0;
        await new Sync(new Peer(response),default).Copy("test","/sdcard/x",output,false,_=>{},()=>false,
            () => ++requests < 4 ? 1024 * 1024 : 0);
        Assert.True(requests >= 4);
        Assert.Equal(data,output.ToArray());
    }

    [Fact]
    public async Task ReceiveHandlesFragmentedBinaryAndReportsProgress()
    {
        var remote = new Peer("OKAYOKAYDATA\u0003\0\0\0a\0bDATA\u0002\0\0\0cdDONE\0\0\0\0"u8.ToArray());
        using var file = new MemoryStream();
        List<long> progress = [];
        await new Sync(remote, default).Copy("abc","/sdcard/x",file,false,progress.Add,() => false);
        Assert.Equal("a\0bcd"u8.ToArray(), file.ToArray());
        Assert.Equal(new long[]{3,5},progress);
        Assert.Equal("0012host:transport:abc0005sync:RECV\t\0\0\0/sdcard/x", Encoding.ASCII.GetString(remote.Requests.ToArray()));
    }

    [Fact]
    public async Task UploadPartitionsLargeFilesAndWaitsForAcknowledgement()
    {
        var peer = new Peer("OKAYOKAYOKAY\0\0\0\0"u8.ToArray());
        var bytes = new byte[65537];
        new Random(55).NextBytes(bytes.AsSpan(0,65536));
        using var file = new MemoryStream(bytes);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        await new Sync(peer, default).Copy("abc","/sdcard/test",file,true,_ => {},() => false,digest:hash);
        Assert.Equal(System.Security.Cryptography.SHA256.HashData(bytes),hash.GetHashAndReset());
        Assert.Equal(bytes[..65536],peer.Requests.ToArray().AsSpan((int)peer.Requests.Length - 65536 - 17,65536).ToArray());
        string data = Encoding.ASCII.GetString(peer.Requests.ToArray());
        Assert.Contains("/sdcard/test,33204DATA\0\0\u0001\0", data);
        Assert.Contains("DATA\u0001\0\0\0\0DONE", data);
    }

    [Theory]
    [InlineData("OKAYOKAYFAIL\u0006\0\0\0denied")]
    [InlineData("OKAYOKAYDATA\0\0\u0002\0")]
    [InlineData("OKAYOKAYDATA\u0003\0\0\0ab")]
    public async Task NeverAcceptsErrorsOversizeOrTruncation(string response)
    {
        var remote = new Peer(Encoding.ASCII.GetBytes(response));
        await Assert.ThrowsAnyAsync<IOException>(() => new Sync(remote, default)
            .Copy("abc","/sdcard/test",Stream.Null,false,_ => {},() => false));
    }
}
