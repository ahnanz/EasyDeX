using EasyDeX.Core;
using System.Text.Json;
using Xunit;

public class AlphaTwoTests
{
    [Fact]
    public void OldLimiterDoesNotSurviveUpgradeAndInputOnlyIsUncapped()
    {
        var prefs = JsonSerializer.Deserialize<Settings>("""{"PrioritizeStream":true,"Audio":false}""")!;
        var busy = LinkStats.From([80,70,100,60,101,90,95]);
        Assert.False(prefs.Audio);
        Assert.Equal(0, busy.LimitFor(prefs, Mode.Desktop, true));
        prefs.TransferMode = "Adaptive";
        Assert.True(busy.LimitFor(prefs, Mode.Desktop, true) > 0);
        Assert.Equal(0, busy.LimitFor(prefs, Mode.Control, true));
        Assert.Equal(0, busy.LimitFor(prefs, Mode.Desktop, false));
        Assert.Equal(0, busy.LimitFor(prefs, null, true));
        prefs.TransferMode = "Custom";
        prefs.CustomKiB = 2048;
        Assert.Equal(2097152, busy.LimitFor(prefs, null, false));
    }

    [Fact]
    public void RateDropsStartupDelayAndRestartsOnNewFile()
    {
        var meter = new TransferMeter();
        const long mb = 1048576;
        meter.Measure(0,0,100*mb);
        meter.Measure(1800,mb,100*mb);
        var result = meter.Measure(2800,17*mb,100*mb);
        Assert.Equal(16*mb,result.Rate);
        Assert.Equal(TimeSpan.FromSeconds(83d/16),result.Remaining);
        Assert.Null(meter.Measure(0,0,200).Remaining);
        Assert.Equal(100,meter.Measure(1000,100,200).Rate);
    }

    [Fact]
    public void PairingOnlyAcceptsExactChallengeAndMatchingConnectService()
    {
        var qr = new Pairing();
        var other = new Pairing();
        Assert.NotEqual(other.Password, qr.Password);
        string listing = $"""
            List of discovered mdns services
            {other.Service} _adb-tls-pairing._tcp. 192.168.1.20:31111
            {qr.Service} _adb-tls-pairing._tcp. 192.168.1.30:31112
            adb-other _adb-tls-connect._tcp. 192.168.1.20:41111
            adb-right _adb-tls-connect._tcp. 192.168.1.30:41112
            """;
        var pair = qr.FindPairingEndpoint(listing);
        Assert.Equal("192.168.1.30:31112", pair);
        Assert.Equal("192.168.1.30:41112", Pairing.FindConnection(listing, pair!, "Successfully paired [guid=adb-right]"));
        Assert.Null(Pairing.FindConnection(listing, pair!, "Successfully paired [guid=adb-other]"));
        Assert.Null(new Pairing().FindPairingEndpoint(listing));
    }

    [Theory]
    [InlineData(Mode.Mirror,true)]
    [InlineData(Mode.Desktop,true)]
    [InlineData(Mode.Control,false)]
    [InlineData(Mode.Audio,false)]
    public void VirtualDesktopStaysActiveAndMirrorPowerPolicyIsOptIn(Mode mode, bool enabled)
    {
        var session = new Session("phone",mode);
        Assert.Equal(mode == Mode.Desktop, session.Arguments(new()).Contains("--keep-active"));
        Assert.Equal(enabled,session.Arguments(new() { SideButton = true }).Contains("--keep-active"));
    }
}
