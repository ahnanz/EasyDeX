global using System;
global using System.Collections.Generic;
global using System.Diagnostics;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using EasyDeX.Core;
global using Forms = System.Windows.Forms;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace EasyDeX;

public partial class App : Application { }
public partial class Artwork : Viewbox { public Artwork() => InitializeComponent(); }

public partial class MainWindow : Window
{
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NanzLab", "EasyDeX");
    static readonly string Config = Path.Combine(Home, "settings.json");
    static readonly string Tools = Path.Combine(Home, "scrcpy-win64-v5.2");
    readonly Bridge adb = new(Tools);
    readonly CancellationTokenSource lifetime = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly DispatcherTimer samplingTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly Forms.NotifyIcon tray = new() { Text = "EasyDeX by NanzLab" };
    readonly Queue<string> log = new();
    Settings prefs;
    string page = "Home";
    bool compact, manualCompact, changing;
    Device? phone;
    string Serial => phone?.Serial ?? throw new InvalidOperationException("Connect and authorize your phone first.");
    CancellationToken Token => lifetime.Token;
    Brush ink = Brushes.White, muted = Brushes.Gray, surface = Brushes.White, edge = Brushes.Gray,
        soft = Brushes.Gray, accent = Brushes.Blue;
    static Brush Paint(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(Home);
        try { prefs = File.Exists(Config) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(Config)) ?? new() : new(); }
        catch (JsonException) { prefs = new(); }
        Theme();
        Devices.SelectionChanged += (_, _) =>
        {
            if (!changing && Devices.SelectedItem is Device d) SelectDevice(d);
        };
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.ContextMenuStrip = new Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Open EasyDeX", null, (_, _) => Restore());
        tray.ContextMenuStrip.Items.Add("Exit", null, (_, _) => Close());
        tray.DoubleClick += (_, _) => Restore();
        StateChanged += (_, _) =>
        {
            if (prefs.Tray && WindowState == WindowState.Minimized) { tray.Visible = true; Hide(); }
        };
        SizeChanged += (_, _) => { if (compact != (ActualWidth < 980 || manualCompact)) Sidebar(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F5) { Navigate(page); _ = Guard(Refresh); }
            if (e.Key == Key.X && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Stop();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            samplingTimer.Stop();
            lifetime.Cancel();
            probe?.Dispose();
            Stop();
            tray.Dispose();
        };
        timer.Tick += async (_, _) =>
        {
            timer.Interval = TimeSpan.FromSeconds(running == null || prefs.Switch ? 4 : 12);
            await Guard(Refresh);
        };
        samplingTimer.Tick += async (_,_) => await Guard(async () =>
        {
            ReadClipboard();
            if (running == null || prefs.PerformanceOverlay || prefs.TransferMode == "Adaptive" ||
                IsActive && page is "Home" or "Displays" or "Diagnostics") await Probe();
        });
        Loaded += async (_, _) =>
        {
            Navigate(adb.Ready ? "Home" : "Connect");
            Notify(adb.Ready ? "Looking for devices…" : "Welcome to EasyDeX. Set up the connection tools to get started.");
            timer.Start();
            samplingTimer.Start();
            await Guard(() => Task.Run(ClearOldDrops));
            await Guard(Refresh);
        };
    }

    void Restore() { Show(); WindowState = WindowState.Normal; Activate(); tray.Visible = false; }
    void Save()
    {
        File.WriteAllText(Config + ".new", JsonSerializer.Serialize(prefs));
        File.Move(Config + ".new", Config, true);
    }
    void Theme()
    {
        var dark = prefs.Theme == "Dark" || (prefs.Theme == "System" &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0);
#pragma warning disable WPF0001
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        ink = Paint(dark ? "#F2F5FF" : "#12203B");
        muted = Paint(dark ? "#A5B4CE" : "#536682");
        edge = Paint(dark ? "#26334B" : "#DFE7F2");
        surface = Paint(dark ? "#141F33" : "#FFFFFF");
        soft = Paint(dark ? "#223557" : "#EAF1FF");
        accent = Paint(dark ? "#8DBBFF" : "#215AD5");
        Background = Paint(dark ? "#0B1221" : "#F5F8FD");
        Foreground = ink;
        Rail.Background = surface;
        Rail.BorderBrush = edge;
        Status.Foreground = muted;
    }

    async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { Notify("Cancelled."); }
        catch (Exception ex) { Notify(string.IsNullOrWhiteSpace(ex.Message) ? "Action failed. Check permissions and the selected device." : ex.Message); }
    }
    void Notify(string text)
    {
        if (Token.IsCancellationRequested) return;
        Status.Text = text;
        Status.ToolTip = text;
        log.Enqueue($"{DateTime.Now:T}   {text}");
        while (log.Count > 100) log.Dequeue();
    }
    static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    TextBlock Text(string value, double size = 14, Brush? brush = null, bool bold = false) => new()
    {
        Text = value, Foreground = brush ?? ink, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
    };
    static T Group<T>(T panel, params UIElement[] children) where T : Panel
    {
        foreach (var item in children) panel.Children.Add(item);
        return panel;
    }
    static StackPanel Stack(params UIElement[] items)
    {
        foreach (FrameworkElement item in items.Skip(1)) item.Margin = new Thickness(0,10,0,0);
        return Group(new StackPanel(), items);
    }
    static WrapPanel Row(params UIElement[] items)
    {
        foreach (FrameworkElement item in items) item.Margin = new Thickness(0,0,8,6);
        return Group(new WrapPanel(), items);
    }
    static Grid Columns(params UIElement[] items)
    {
        var grid = new Grid();
        foreach (var child in items)
        {
            if (grid.Children.Count > 0) grid.ColumnDefinitions.Add(new() { Width = new GridLength(12) });
            Grid.SetColumn(child, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new());
            grid.Children.Add(child);
        }
        return grid;
    }
    Border Card(params UIElement[] items) => new()
    {
        Child = Stack(items), Padding = new Thickness(19), CornerRadius = new CornerRadius(15),
        Background = surface, BorderBrush = edge, BorderThickness = new Thickness(1)
    };
    void Add(params FrameworkElement[] items)
    {
        foreach (var item in items) { item.Margin = new Thickness(0,0,0,15); Body.Children.Add(item); }
    }
    Button Btn(string label, Action action, bool primary = false)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("Action"),
            Background = primary ? Paint("#2563EB") : soft, Foreground = primary ? Brushes.White : accent,
            FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += async (_, _) => await Guard(() => { action(); return Task.CompletedTask; });
        return b;
    }
    Button RunBtn(string label, Func<Task> action, bool primary = false)
    {
        var b = Btn(label, () => {}, primary);
        b.Click += async (_, _) => { b.IsEnabled = false; await Guard(action); b.IsEnabled = true; };
        return b;
    }
    static ComboBox Choice(IEnumerable<string> values, string current, Action<string> changed)
    {
        var c = new ComboBox { ItemsSource = values.ToArray(), SelectedItem = current, MinWidth = 125 };
        c.SelectionChanged += (_,_) => { if (c.SelectedItem is string s) changed(s); };
        return c;
    }
    CheckBox Toggle(string label, bool initial, Action<bool> changed)
    {
        var c = new CheckBox { Content = label, IsChecked = initial, Foreground = ink };
        c.Click += async (_,_) => await Guard(() => { changed(c.IsChecked == true); Save(); return Task.CompletedTask; });
        return c;
    }
    void Sidebar()
    {
        compact = ActualWidth < 980 || manualCompact;
        Rail.Width = compact ? 82 : 210;
        Wordmark.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Nav.Children.Clear();
        LowerNav.Children.Clear();
        void Link(string glyph, string title, bool bottom = false, Action? click = null)
        {
            var b = Btn(title, click ?? (() => Navigate(title)));
            var icon = Text(glyph, 17, page == title ? accent : muted);
            icon.FontFamily = new FontFamily("Segoe Fluent Icons");
            var label = Text(title, 14, page == title ? accent : muted, page == title);
            label.Margin = new Thickness(13,0,0,0);
            b.Content = compact ? icon : Group(new StackPanel { Orientation = Orientation.Horizontal }, icon, label);
            b.ToolTip = title;
            b.Background = page == title ? soft : Brushes.Transparent;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            b.Margin = new Thickness(0,0,0,4);
            (bottom ? LowerNav : Nav).Children.Add(b);
        }
        Link("\uE80F", "Home"); Link("\uE88A", "Connect"); Link("\uE7F4", "Displays");
        Link("\uE8A7", "Universal Mirror");
        Link("\uE8B7", "EasyTransfer"); Link("\uE71D", "Apps"); Link("\uE77F", "Clipboard");
        Link("\uE722", "Captures"); Link("\uE756", "Android shell");
        Link("\uE9D9", "Diagnostics", true); Link("\uE713", "Settings", true);
        Link("\uE700", "Toggle sidebar", true, () => { manualCompact = !manualCompact; Sidebar(); });
    }
    int view;
    void Navigate(string name)
    {
        updateQueue = null;
        reloadFiles = null;
        qrSession?.Cancel();
        shellSession?.Cancel();
        page = Heading.Text = name;
        view++;
        Sidebar();
        Body.Children.Clear();
        Scroll.ScrollToTop();
        if (phone == null && name is "Displays" or "EasyTransfer" or "Apps" or "Captures" or "Android shell")
            Add(Hero(), Text("Connect an authorized device to use " + name + ".", 15, muted));
        else switch (page)
        {
            case "Home": Dashboard(); break;
            case "Connect": Setup(); break;
            case "Displays": Displays(); break;
            case "Universal Mirror": UniversalMirror(); break;
            case "EasyTransfer": Files(); break;
            case "Apps": Apps(); break;
            case "Clipboard": Clipboards(); break;
            case "Captures": Captures(); break;
            case "Android shell": AndroidShell(); break;
            case "Diagnostics": Diagnostics(); break;
            case "Settings": Preferences(); break;
        }
        if (SystemParameters.ClientAreaAnimation)
            Body.BeginAnimation(OpacityProperty, new DoubleAnimation(.4, 1, TimeSpan.FromMilliseconds(160)));
    }
}
