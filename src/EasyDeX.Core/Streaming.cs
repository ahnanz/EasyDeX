namespace EasyDeX.Core;

public enum Mode { Mirror, Desktop, Display, Control, App, Record, Audio, UniversalMirror }
public record Profile(string Name, int Size, int Fps, int Mbps)
{
    public static readonly Profile[] Presets = [
        new("Balanced", 1920, 60, 12), new("Power saving", 1280, 30, 4),
        new("High quality", 2560, 60, 24), new("Low latency", 1920, 60, 8)
    ];
}

public class Settings
{
    public string Theme { get; set; } = "System";
    public Profile Quality { get; set; } = Profile.Presets[0];
    public string Codec { get; set; } = "h264";
    public string Decoder { get; set; } = "auto";
    public string Modifier { get; set; } = "lalt";
    public bool CaptureMouse { get; set; }
    public bool LocalKeyboard { get; set; } = true;
    public bool ShowDesktopIme { get; set; }
    public int DesktopWidth { get; set; } = 1600;
    public bool StreamDock { get; set; } = true;
    public bool AutoHideDock { get; set; } = true;
    public bool PerformanceOverlay { get; set; }
    public string DropFolder { get; set; } = "/sdcard/Download";
    public bool Audio { get; set; } = true;
    public bool Clipboard { get; set; } = true;
    public bool History { get; set; }
    public bool Fullscreen { get; set; }
    public bool Reconnect { get; set; } = true;
    public bool Switch { get; set; }
    public bool Adaptive { get; set; }
    public string NavigationBar { get; set; } = "When locked";
    public string TransferMode { get; set; } = "Maximum speed";
    public int CustomKiB { get; set; } = 8192;
    public bool KeepDesktopActive { get; set; }
    public bool SideButton { get; set; }
    public bool Tray { get; set; }
    public string Downloads { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    public string Captures { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "EasyDeX");
    public List<string> Favorites { get; set; } = [];
    public List<string> Folders { get; set; } = ["/sdcard/Download", "/sdcard/DCIM"];
    public string? LastEndpoint { get; set; }
    public List<string> UniversalEndpoints { get; set; } = [];
    public Profile UniversalQuality { get; set; } = Profile.Presets[0];
    public bool UniversalAudio { get; set; } = true;
    public bool UniversalFullscreen { get; set; }

    public Settings Defaults() => new() { Favorites = Favorites, Folders = Folders, LastEndpoint = LastEndpoint,
        UniversalEndpoints = UniversalEndpoints };
}

public record Session(string Serial, Mode Mode, int Display = 0, string? Package = null, string? Recording = null)
{
    public int? AndroidApi { get; init; }
    public bool Compatibility { get; init; }
    public bool ViewOnly { get; init; }
    public Profile? UniversalProfile { get; init; }
    public bool? UniversalAudio { get; init; }
    public bool? UniversalFullscreen { get; init; }
    public bool RetryMirror(int exitCode, TimeSpan elapsed) => Mode == Mode.UniversalMirror &&
        !Compatibility && Recording == null && exitCode == 1 && elapsed < TimeSpan.FromSeconds(20);

    public bool Virtual => Mode is Mode.Desktop or Mode.App;
    public bool Video => Mode is not (Mode.Audio or Mode.Control);
    public bool Captured(Settings settings) => Mode == Mode.Control || settings.CaptureMouse;

    public static int FitWindow(int width, int workWidth, int workHeight)
    {
        // Leave room for window chrome and the taskbar; keep the client 16:9.
        var available = Math.Min(workWidth * .92, workHeight * .90 * 16 / 9);
        return Math.Max(16, (int)Math.Min(width, available) / 16 * 16);
    }

    public IEnumerable<string> Arguments(Settings s, Profile? wireless = null, int workWidth = 3840, int workHeight = 2160)
    {
        if (Mode == Mode.UniversalMirror)
        {
            foreach (var argument in UniversalArguments(s, wireless)) yield return argument;
            yield break;
        }
        var quality = wireless ?? s.Quality;
        yield return $"--serial={Serial}";
        yield return $"--window-title=EasyDeX  •  {Package ?? Mode.ToString()}";
        yield return $"--shortcut-mod={s.Modifier}";
        if (Mode != Mode.Audio)
        {
            // The SDK path sets the virtual display ID on every key event,
            // rather than relying on the last focused physical keyboard.
            yield return Virtual && s.LocalKeyboard ? "--keyboard=sdk" : "--keyboard=uhid";
            if (Captured(s)) yield return "--mouse=uhid";
            else
            {
                yield return "--mouse=sdk";
                yield return "--mouse-bind=++++:bhsn";
            }
        }
        if (!s.Clipboard) yield return "--no-clipboard-autosync";
        if (Display > 0) yield return $"--display-id={Display}";
        if (!s.Audio && Mode != Mode.Audio || Mode == Mode.Control) yield return "--no-audio";
        if (Recording != null) yield return $"--record={Recording}";
        if (Mode is Mode.Control or Mode.Audio)
        {
            yield return "--no-video";
            if (Mode == Mode.Audio) yield return "--no-control";
            yield break;
        }
        Paths.Quote(s.DropFolder);
        yield return "--push-target=" + s.DropFolder.TrimEnd('/') + "/";
        if (Virtual)
        {
            // The Samsung launcher needs more vertical space than 720p at 160 dpi.
            // Only constrain the encoder below, never the Android workspace.
            var width = s.DesktopWidth is 1920 or 2560 ? s.DesktopWidth : 1600;
            yield return $"--new-display={width}x{width * 9 / 16}/160";
            yield return "--render-fit=letterbox";
            if (!s.Fullscreen)
                yield return $"--window-width={FitWindow(width, workWidth, workHeight)}";
            yield return "--vd-name=EasyDeX";
            yield return s.ShowDesktopIme ? "--display-ime-policy=local" : "--display-ime-policy=hide";
            yield return "--vd-desktop-mode";
            yield return "--no-vd-destroy-content";
            if (Package != null) yield return $"--start-app={Package}";
        }
        if (Virtual || Mode == Mode.Mirror && (s.KeepDesktopActive || s.SideButton))
            yield return "--keep-active";
        if (s.Fullscreen) yield return "--fullscreen";
        yield return $"--max-size={quality.Size}";
        yield return $"--video-codec={(wireless == null ? s.Codec : "h264")}";
        yield return "--video-buffer=0";
        if (wireless != null && s.Audio) yield return "--audio-buffer=35";
        yield return $"--max-fps={quality.Fps}";
        yield return $"--video-bit-rate={quality.Mbps}M";
        yield return $"--hwdec={s.Decoder}";
        yield return "--print-fps";
    }

    IEnumerable<string> UniversalArguments(Settings settings, Profile? wireless)
    {
        if (AndroidApi is < 21) throw new NotSupportedException("Universal Mirror requires Android 5.0 or newer.");
        var profile = Compatibility ? Profile.Presets[1] : UniversalProfile ?? wireless ?? settings.Quality;
        yield return "--serial=" + Serial;
        yield return "--window-title=EasyDeX  •  Universal Mirror";
        yield return "--shortcut-mod=" + settings.Modifier;
        yield return "--video-codec=h264";
        yield return "--max-size=" + profile.Size;
        yield return "--max-fps=" + profile.Fps;
        yield return $"--video-bit-rate={profile.Mbps}M";
        yield return Compatibility ? "--hwdec=disabled" : "--hwdec=auto";
        yield return "--print-fps";
        if (UniversalFullscreen ?? settings.Fullscreen) yield return "--fullscreen";
        if (Compatibility || !(UniversalAudio ?? settings.Audio) || AndroidApi is < 30) yield return "--no-audio";
        else if (wireless != null) yield return "--audio-buffer=35";
        if (ViewOnly)
        {
            yield return "--no-control";
            yield break;
        }
        yield return "--keyboard=sdk";
        yield return "--mouse=sdk";
        if (!settings.Clipboard) yield return "--no-clipboard-autosync";
    }
}
