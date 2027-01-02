using EasyDeX.Core;
using Xunit;

public class DesktopTests
{
    [Fact]
    public void DesktopLauncherFiltersComponentsAndNeverTargetsPhoneDisplay()
    {
        var packages = DesktopNavigation.Packages("3 activities found:\n com.test/.Main\r\ncom.test/.Other\nbad;name/.Main");
        Assert.Equal("com.test", Assert.Single(packages));
        Assert.Contains("--display 12 ", DesktopNavigation.Launch(12, packages[0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => DesktopNavigation.Launch(0, packages[0]));
        Assert.Throws<ArgumentException>(() => DesktopNavigation.Launch(12, "bad;name"));
    }

    [Theory]
    [InlineData("  KeyguardServiceDelegate\n    showing=true\n    secure=false", true)]
    [InlineData("KeyguardServiceDelegate:\r\n  showing=false", false)]
    [InlineData("  mKeyguardShowing=true", true)]
    [InlineData("OtherWindow\n  showing=true", null)]
    [InlineData("Permission denied", null)]
    public void NavigationDetectsKeyguardRatherThanUnrelatedWindows(string policy, bool? expected)
        => Assert.Equal(expected, DesktopNavigation.Locked(policy));

    [Fact]
    public void ResetRestoresManualStreamingAndKeepsSavedPhoneData()
    {
        var saved = new Settings { Adaptive = true, Decoder = "disabled", DesktopWidth = 2560,
            LastEndpoint = "192.168.1.2:34567", Favorites = ["example.app"], Folders = ["/sdcard/Music"] };
        var reset = saved.Defaults();
        Assert.False(reset.Adaptive);
        Assert.Equal("auto", reset.Decoder);
        Assert.Equal(1600, reset.DesktopWidth);
        Assert.Equal(saved.LastEndpoint, reset.LastEndpoint);
        Assert.Equal(saved.Favorites, reset.Favorites);
        Assert.Equal(saved.Folders, reset.Folders);
    }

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
        Assert.Contains("--display-ime-policy=hide", args);
        Assert.Contains("--keep-active", args);
        Assert.DoesNotContain("--display-id=0", args);
        var fallback = session.Arguments(new() { CaptureMouse = true, LocalKeyboard = false }).ToArray();
        Assert.Contains("--mouse=uhid", fallback);
        Assert.Contains("--keyboard=uhid", fallback);
        Assert.Contains("--display-ime-policy=hide", fallback);
        Assert.Contains("--display-ime-policy=local", session.Arguments(new() { ShowDesktopIme = true }));
    }

    [Fact]
    public void WeakWifiScalesVideoWithoutShrinkingDesktopOrStartupWindow()
    {
        var session = new Session("phone", Mode.Desktop);
        foreach (var profile in new[] { LinkStats.Clear, LinkStats.Responsive, LinkStats.Constrained })
        {
            var args = session.Arguments(new(), profile, 1920, 1152).ToArray();
            Assert.Contains("--new-display=1600x900/160", args);
            Assert.Contains("--window-width=1600", args);
            Assert.Contains($"--max-size={profile.Size}", args);
        }
    }

    [Fact]
    public void SmallWorkAreaShrinksOnlyTheClientAndFullscreenDoesNotSetWindowWidth()
    {
        var session = new Session("phone", Mode.Desktop);
        var settings = new Settings { DesktopWidth = 1920 };
        var args = session.Arguments(settings, LinkStats.Constrained, 1366, 728).ToArray();
        Assert.Contains("--new-display=1920x1080/160", args);
        var width = int.Parse(args.Single(v => v.StartsWith("--window-width=")).Split('=')[1]);
        Assert.InRange(width, 1024, 1280);
        Assert.True(width * 9 / 16 < 728);
        settings.Fullscreen = true;
        Assert.DoesNotContain(session.Arguments(settings), v => v.StartsWith("--window-width="));
    }

    [Fact]
    public void MirrorKeepsPhoneKeyboardAndAcceptsSpacesInDropPath()
    {
        var session = new Session("phone", Mode.Mirror);
        var args = session.Arguments(new() { DropFolder = "/sdcard/PC files/" }).ToArray();
        Assert.Contains("--keyboard=uhid", args);
        Assert.False(session.RetryMirror(1, TimeSpan.Zero));
        Assert.Contains("--mouse=sdk", args);
        Assert.DoesNotContain(args, v => v.StartsWith("--display-ime-policy="));
        Assert.Contains("--push-target=/sdcard/PC files/", args);
        Assert.Throws<ArgumentException>(() => session.Arguments(new() { DropFolder = "/sdcard/../data" }).ToArray());
    }

    [Theory]
    [InlineData(21, true)]
    [InlineData(29, true)]
    [InlineData(30, false)]
    [InlineData(37, false)]
    public void MirrorAudioDependsOnAndroidVersionNotBrand(int api, bool silent)
    {
        var session = new Session("tablet", Mode.UniversalMirror) { AndroidApi = api };
        var args = session.Arguments(new(), LinkStats.Clear).ToArray();
        Assert.Equal(silent, args.Contains("--no-audio"));
        Assert.Equal(!silent, args.Contains("--audio-buffer=35"));
        Assert.DoesNotContain(args, a => a.Contains("uhid") || a.StartsWith("--vd-") || a.StartsWith("--new-display"));
    }

    [Fact]
    public void CompatibilityRetriesOnlyEarlyMirrorErrorsAndOverridesUnsupportedOptions()
    {
        var mirror = new Session("device", Mode.UniversalMirror);
        Assert.True(mirror.RetryMirror(1, TimeSpan.FromSeconds(2)));
        Assert.False(mirror.RetryMirror(2, TimeSpan.Zero));
        Assert.False(mirror.RetryMirror(0, TimeSpan.Zero));
        Assert.False(mirror.RetryMirror(1, TimeSpan.FromMinutes(1)));
        Assert.False((mirror with { Recording = "capture.mp4" }).RetryMirror(1, TimeSpan.Zero));
        var retry = mirror with { Compatibility = true };
        Assert.False(retry.RetryMirror(1, TimeSpan.Zero));
        var args = retry.Arguments(new() { Codec = "av1", Decoder = "d3d11va", CaptureMouse = true,
            SideButton = true }, LinkStats.Clear).ToArray();
        foreach (var flag in new[] { "--video-codec=h264", "--max-size=1280", "--max-fps=30", "--hwdec=disabled",
            "--no-audio", "--mouse=sdk", "--keyboard=sdk" }) Assert.Contains(flag, args);
        Assert.DoesNotContain("--keep-active", args);
    }

    [Fact]
    public void ViewOnlyNeverEnablesInputEvenOnRetry()
    {
        var session = new Session("device", Mode.UniversalMirror) { ViewOnly = true };
        foreach (var attempt in new[] { session, session with { Compatibility = true } })
        {
            var args = attempt.Arguments(new() { SideButton = true, CaptureMouse = true }).ToArray();
            Assert.Contains("--no-control", args);
            Assert.DoesNotContain(args, a => a.StartsWith("--mouse") || a.StartsWith("--keyboard") ||
                a.StartsWith("--push-target") || a == "--keep-active");
        }
        Assert.Throws<NotSupportedException>(() => (session with { AndroidApi = 20 }).Arguments(new()).ToArray());
    }

    [Fact]
    public void UniversalSettingsAreIndependentFromSamsungAndSurviveRetry()
    {
        var settings = new Settings { Audio = true, Fullscreen = false, Quality = Profile.Presets[0],
            UniversalAudio = false, UniversalFullscreen = true, UniversalQuality = Profile.Presets[1] };
        var samsung = new Session("galaxy", Mode.Mirror);
        var before = samsung.Arguments(settings).ToArray();
        var universal = new Session("xiaomi", Mode.UniversalMirror) {
            UniversalProfile = settings.UniversalQuality, UniversalAudio = settings.UniversalAudio,
            UniversalFullscreen = settings.UniversalFullscreen
        };
        var args = universal.Arguments(settings, LinkStats.Clear).ToArray();
        Assert.Contains("--no-audio", args);
        Assert.Contains("--fullscreen", args);
        Assert.Contains("--max-size=1280", args);
        Assert.DoesNotContain("--no-audio", before);
        Assert.DoesNotContain("--fullscreen", before);
        Assert.Equal(before, samsung.Arguments(settings).ToArray());
        Assert.Contains("--no-audio", (universal with { Compatibility = true }).Arguments(settings));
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
