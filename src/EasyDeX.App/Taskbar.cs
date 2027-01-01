using System.Windows.Input;
using System.Windows.Interop;

namespace EasyDeX;

public partial class MainWindow
{
    sealed partial class StreamTools
    {
        Window? launcher;
        readonly TextBlock clock = new(), charge = new();
        readonly StackPanel pins = new() { Orientation = Orientation.Horizontal };
        readonly StackPanel status = new() { Orientation = Orientation.Horizontal };
        readonly StackPanel shortcuts = new() { Orientation = Orientation.Horizontal };
        long nextStatus;

        Button Tool(string glyph, string hint, Action action, string? label = null)
        {
            var button = main.Btn("", action);
            button.Style = (Style)main.FindResource("StreamAction");
            button.Background = Brushes.Transparent;
            button.Foreground = Brushes.White;
            button.ToolTip = hint;
            ToolTipService.SetInitialShowDelay(button, 250);
            System.Windows.Automation.AutomationProperties.SetName(button, hint);
            var icon = main.Text(glyph, 17, Brushes.White);
            icon.FontFamily = new FontFamily("Segoe Fluent Icons");
            var content = Group(new StackPanel { Orientation = Orientation.Horizontal }, icon);
            if (label != null)
            {
                var text = main.Text(label, 13, Brushes.White, true);
                text.Margin = new Thickness(7,0,0,0);
                content.Children.Add(text);
            }
            button.Content = content;
            return button;
        }

        async Task DesktopCommand(Func<int,string> command)
        {
            if (disposed || main.stream != process || main.desktopId is not int id || id <= 0) return;
            try
            {
                var result = await main.adb.Shell(session.Serial, command(id), scope.Token, 8);
                if (result.Contains("Error:")) ShowMessage(result);
            }
            catch (Exception e) when (e is IOException or TimeoutException) { ShowMessage(e.Message); }
        }

        void Launch(string package)
        {
            launcher?.Close();
            _ = main.Guard(() => DesktopCommand(id => DesktopNavigation.Launch(id, package)));
        }

        Grid Taskbar()
        {
            Button Key(string glyph, string label, string code) => Tool(glyph, label, () =>
                _ = main.Guard(() => DesktopCommand(id => $"input -d {id} keyevent KEYCODE_{code}")));
            var nav = Group(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left },
                Key("\uE7C4", "Recents", "APP_SWITCH"), Key("\uEA3A", "Home", "HOME"), Key("\uE76B", "Back", "BACK"));
            nav.Margin = new Thickness(8,0,0,0);
            void Pin(string glyph, string title, string color, string package)
            {
                var button = Tool(glyph, title, () => Launch(package));
                button.Background = Paint(color);
                button.Padding = new Thickness(7);
                button.Margin = new Thickness(5,0,5,0);
                button.VerticalAlignment = VerticalAlignment.Center;
                pins.Children.Add(button);
            }
            Pin("\uE717", "Phone", "#108848", "com.samsung.android.dialer");
            Pin("\uE8BD", "Messages", "#246BDA", "com.google.android.apps.messaging");
            Pin("\uE722", "Camera", "#53576A", "com.sec.android.app.camera");
            var apps = Group(shortcuts, Tool("\uE721", "Search apps", OpenLauncher),
                Tool("\uE80A", "All apps", OpenLauncher), pins);
            apps.HorizontalAlignment = HorizontalAlignment.Center;
            var transport = main.Text(main.phone?.Wireless == true ? "\uE701" : "\uE88E", 16, Brushes.White);
            transport.FontFamily = new FontFamily("Segoe Fluent Icons");
            transport.ToolTip = main.phone?.Wireless == true ? "Wi-Fi connection" : "USB connection";
            charge.Foreground = clock.Foreground = Brushes.White;
            charge.VerticalAlignment = clock.VerticalAlignment = VerticalAlignment.Center;
            charge.Margin = new Thickness(10,0,12,0);
            charge.ToolTip = "Phone battery";
            clock.TextAlignment = TextAlignment.Center;
            clock.FontSize = 12;
            Group(status, Tool("\uE8B7", "Phone files", ToggleDrawer), transport, charge);
            var tray = Group(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right },
                status, clock);
            tray.Margin = new Thickness(0,0,12,0);
            return Group(new Grid(), nav, apps, tray);
        }

        void UpdateStatus(double width)
        {
            pins.Visibility = width >= 620 ? Visibility.Visible : Visibility.Collapsed;
            status.Visibility = width >= 510 ? Visibility.Visible : Visibility.Collapsed;
            clock.Visibility = width >= 350 ? Visibility.Visible : Visibility.Collapsed;
            shortcuts.Visibility = width >= 310 ? Visibility.Visible : Visibility.Collapsed;
            if (Environment.TickCount64 < nextStatus) return;
            nextStatus = Environment.TickCount64 + 1000;
            clock.Text = DateTime.Now.ToString("t") + "\n" + DateTime.Now.ToString("ddd, M/d");
            charge.Text = main.battery.Text.Split(' ')[0];
        }

        void OpenLauncher()
        {
            if (launcher != null) { launcher.Close(); return; }
            var search = new TextBox { ToolTip = "Search by app or package name" };
            var list = new ListBox { Height = 235, BorderThickness = new Thickness(0) };
            var detail = main.Text("Reading phone apps…", 12, main.muted);
            string[] packages = [];
            void Filter()
            {
                list.ItemsSource = packages.Where(p => p.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(main.prefs.Favorites.Contains).ThenBy(p => p).ToArray();
                list.SelectedIndex = 0;
                detail.Text = $"{list.Items.Count} apps  ·  Double-click or press Enter to open";
            }
            void Open() { if (list.SelectedItem is string package) Launch(package); }
            var window = launcher = new Window
            {
                Title = "Desktop apps", ShowInTaskbar = false, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 410, SizeToContent = SizeToContent.Height,
                Content = main.Card(main.Text("Search desktop apps", 17, main.ink, true), search, list, detail)
            };
            new WindowInteropHelper(window).Owner = video;
            search.TextChanged += (_,_) => Filter();
            list.MouseDoubleClick += (_,_) => Open();
            window.PreviewKeyDown += (_,e) =>
            {
                if (e.Key == Key.Escape) window.Close();
                if (e.Key == Key.Enter) Open();
            };
            window.Closed += (_,_) => launcher = null;
            window.Deactivated += (_,_) => window.Dispatcher.InvokeAsync(() =>
            {
                if (launcher == window && !window.IsActive) window.Close();
            });
            window.Show();
            search.Focus();
            _ = main.Guard(async () =>
            {
                var raw = await main.adb.Shell(session.Serial,
                    "cmd package query-activities --brief --components -a android.intent.action.MAIN -c android.intent.category.LAUNCHER", scope.Token);
                if (launcher != window) return;
                packages = DesktopNavigation.Packages(raw);
                Filter();
            });
        }
    }
}
