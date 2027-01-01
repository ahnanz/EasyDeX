using EasyDeX.Core;
using Xunit;

public class BridgeTests
{
    [Fact]
    public void PrefersAuthorizedUsbAndRecognizesWirelessDiscovery()
    {
        var list = Device.Parse("""
            List of devices attached
            adb-Galaxy-0._adb-tls-connect._tcp device product:abc model:Galaxy_S23
            OtherPhone unauthorized usb:1-2
            R123 device model:SM_S918B
            192.168.1.5:37125 offline
            """);
        Assert.Equal("R123", list.First().Serial);
        Assert.True(list[1].Wireless);
        Assert.Equal("Galaxy S23", list[1].Model);
        Assert.Equal(2, list.Count(x => x.State == "device"));
    }

    [Theory]
    [InlineData("192.168.0.1:0")]
    [InlineData("1.2.3.4:99999")]
    [InlineData("-s")]
    [InlineData("10.1.1.1:5555;dir")]
    public void RejectsInvalidEndpoints(string value) => Assert.Throws<ArgumentException>(() => Bridge.Endpoint(value));

    [Fact]
    public void ControlOnlyTargetsExistingDisplayWithoutStartingVirtualDesktop()
    {
        var displays = Bridge.Displays("    --display-id=0 (1080x1920)\n    --display-id=232 (DeX)");
        var args = new Session("phone", Mode.Control, displays.Last()).Arguments(new() { Clipboard = false }).ToArray();
        Assert.Contains("--display-id=232", args);
        Assert.Contains("--mouse=uhid", args);
        Assert.Contains("--no-video", args);
        Assert.Contains("--no-audio", args);
        Assert.Contains("--no-clipboard-autosync", args);
        Assert.DoesNotContain("--vd-desktop-mode", args);
    }

    [Fact]
    public void AppLaunchUsesSeparateDisplayAndAdaptiveProfile()
    {
        var args = new Session("phone", Mode.App, Package:"com.example").Arguments(new(), LinkStats.Constrained).ToArray();
        Assert.Contains("--new-display=1600x900/160", args);
        Assert.Contains("--max-size=1280", args);
        Assert.Contains("--vd-desktop-mode", args);
        Assert.Contains("--start-app=com.example", args);
        Assert.Contains("--video-bit-rate=4M", args);
        Assert.Contains("--max-fps=60", args);
        Assert.Contains("--video-buffer=0", args);
    }

    [Fact]
    public void WirelessPolicyRespondsToRepeatedDelayButIgnoresSingleOutlier()
    {
        var clear = LinkStats.From([3,4,2,4,6,5,5,6,7,450]);
        var slow = LinkStats.From([8,9,7,80,5,9,82,6,10,5]);
        Assert.Equal(LinkStats.Clear, clear.Recommended);
        Assert.Equal(LinkStats.Constrained, slow.Recommended);
        Assert.Equal(0, clear.TransferLimit);
        Assert.Equal(0, slow.TransferLimit); // Sporadic spikes alone should not throttle a copy.
        var session = new Session("phone",Mode.Mirror);
        var settings = new Settings { Codec = "av1" };
        Assert.Contains("--video-codec=av1", session.Arguments(settings));
        Assert.Contains("--video-codec=h264", session.Arguments(settings, slow.Recommended));
    }

    [Fact]
    public void SharedStorageIsQuotedAndCannotEscapeDestination()
    {
        Assert.Equal("'/sdcard/It'\\''s $(echo hello)'", Paths.Quote("/sdcard/It's $(echo hello)"));
        Assert.Throws<ArgumentException>(() => Paths.Quote("/sdcard/../data"));
        Assert.Throws<ArgumentException>(() => Paths.Quote("/sdcard2/Music"));
        foreach (var name in new[] { "..", "../a", @"..\a", "CON.txt", "f:stream", "foo." })
            Assert.Throws<ArgumentException>(() => Paths.Leaf(name));
        Assert.Equal("Photo (2).jpg", Paths.Unique("Photo.jpg", 2));
    }
}
