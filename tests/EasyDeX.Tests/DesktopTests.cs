using EasyDeX.Core;
using Xunit;

public class DesktopTests
{
    [Theory]
    [InlineData(Mode.Desktop)]
    [InlineData(Mode.App)]
    public void DesktopTargetsKeyboardAndMouseToTheVirtualDisplay(Mode mode)
    {
        var session = new Session("phone", mode);
        var args = session.Arguments(new Settings()).ToArray();
        Assert.Contains("--keyboard=sdk", args);
        Assert.Contains("--mouse=sdk", args);
        Assert.Contains("--mouse-bind=++++:bhsn", args);
        Assert.Contains("--display-ime-policy=local", args);
        Assert.Contains("--keep-active", args);
        Assert.DoesNotContain("--display-id=0", args);
        var fallback = session.Arguments(new() { CaptureMouse = true, LocalKeyboard = false }).ToArray();
        Assert.Contains("--mouse=uhid", fallback);
        Assert.Contains("--keyboard=uhid", fallback);
        Assert.DoesNotContain("--display-ime-policy=local", fallback);
    }

    [Fact]
    public void MirrorKeepsPhoneKeyboardAndAcceptsSpacesInDropPath()
    {
        var session = new Session("phone", Mode.Mirror);
        var args = session.Arguments(new() { DropFolder = "/sdcard/PC files/" }).ToArray();
        Assert.Contains("--keyboard=uhid", args);
        Assert.Contains("--mouse=sdk", args);
        Assert.DoesNotContain("--display-ime-policy=local", args);
        Assert.Contains("--push-target=/sdcard/PC files/", args);
        Assert.Throws<ArgumentException>(() => session.Arguments(new() { DropFolder = "/sdcard/../data" }).ToArray());
    }

    [Theory]
    [InlineData("Asleep", "power_button", true)]
    [InlineData("DOZING", "4", true)]
    [InlineData("Dozing", "timeout", false)]
    [InlineData("Awake", "power_button", false)]
    [InlineData("Asleep", "device_admin", false)]
    [InlineData("Asleep", "power_button_extra", false)]
    public void OnlyNewPhysicalSleepRequestsToggleThePanel(string wake, string reason, bool shouldToggle)
    {
        var last = PowerSample.Parse("  mWakefulness=Awake\n mLastSleepReason=unknown");
        var current = PowerSample.Parse($"  mWakefulness={wake}\r\n  mLastSleepReason={reason}\r\n");
        Assert.Equal(shouldToggle, current.IsSideButtonSleepAfter(last));
        Assert.False(current.IsSideButtonSleepAfter(null));
        Assert.False(current.IsSideButtonSleepAfter(current));
    }
}
