using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace EasyDeX;

public partial class MainWindow
{
    // The video surface belongs to SDL, not the WPF dashboard. Use an owned
    // tool window so it follows this session without floating over other apps.
    sealed partial class StreamTools : IDisposable
    {
        const int Off = 0x4510, On = 0x4511;
        readonly MainWindow main;
        readonly Process process;
        readonly Session session;
        readonly string destination;
        readonly HwndSource host;
        readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
        readonly TextBlock message, performance;
        readonly WrapPanel buttons;
        readonly Window dock;
        readonly CancellationTokenSource scope = new();
        Window? drawer, dropSurface;
        Window? navigation;
        bool? locked;
        bool checkingLock;
        long nextCheck;
        DateTime lastDrag;
        nint video;
        bool registered, disposed, exporting;
        long controlsUntil, drawerUntil;
        DateTime hideMessage;

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct CursorPoint { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out CursorPoint point);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint window, StringBuilder name, int capacity);
        [DllImport("user32.dll")] static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
        [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Rect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(nint window, ref CursorPoint point);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
        [DllImport("user32.dll")] static extern bool IsIconic(nint window);
        [DllImport("user32.dll")] static extern bool IsWindow(nint window);
        [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window, int id);

        public StreamTools(MainWindow main, Process process, Session session)
        {
            this.main = main;
            this.process = process;
            this.session = session;
            destination = main.prefs.DropFolder;
            host = (HwndSource)PresentationSource.FromVisual(main);
            message = main.Text("", 12, Brushes.White);
            performance = main.Text("", 12, Paint("#BCCEE7"));
            message.MaxWidth = 300;
            message.Visibility = performance.Visibility = Visibility.Collapsed;
            var files = Tool("\uE8B7", $"Browse phone files · Drop here to send to {destination}", ToggleDrawer, "Files");
            var panelOff = Tool("\uE708", "Turn phone screen off · Left Alt+C", () => main.PanelPower(false), "Screen off");
            var panelOn = Tool("\uE706", "Restore phone screen · Left Alt+Shift+C", () => main.PanelPower(true), "On");
            buttons = Group(new WrapPanel(), files, new Border { Width = 1, Height = 18, Background = Paint("#526177"), Margin = new Thickness(5,0,5,0) }, panelOff, panelOn);
            buttons.Visibility = main.prefs.StreamDock ? Visibility.Visible : Visibility.Collapsed;
            var box = new Border { Background = Paint("#F21A2231"), BorderBrush = Paint("#526177"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15),
                Padding = new Thickness(5), Child = Stack(buttons, performance, message) };
            message.Margin = performance.Margin = new Thickness(8,4,8,4);
            dock = new Window
            {
                Title = "EasyDeX controls", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight,
                AllowsTransparency = true, Background = Brushes.Transparent, Content = box, AllowDrop = true
            };
            dock.SourceInitialized += (_, _) =>
                ((HwndSource)PresentationSource.FromVisual(dock)).AddHook(KeepVideoFocus);
            AttachDrop(dock, () => destination, box);
            host.AddHook(Hotkey);
            timer.Tick += Tick;
            timer.Start();
        }

        nint Hotkey(nint window, int msg, nint wparam, nint lparam, ref bool handled)
        {
            if (msg == 0x0312 && (wparam == Off || wparam == On) && video != 0 &&
                GetForegroundWindow() == video && main.stream == process)
            {
                handled = true;
                main.PanelPower(wparam == On);
            }
            return 0;
        }

        void SetKeys(bool active)
        {
            if (registered == active) return;
            registered = active;
            if (active)
            {
                // MOD_NOREPEAT | MOD_ALT, with and without MOD_SHIFT.
                var off = RegisterHotKey(host.Handle, Off, 0x4001, 'C');
                var on = RegisterHotKey(host.Handle, On, 0x4005, 'C');
                if (!off || !on) ShowMessage("Alt+C shortcut conflict. Use the Screen off and On buttons.");
            }
            else
            {
                UnregisterHotKey(host.Handle, Off);
                UnregisterHotKey(host.Handle, On);
            }
        }

        void Tick(object? sender, EventArgs args)
        {
            if (disposed || main.stream != process || process.HasExited) { Dispose(); return; }
            if (video == 0)
            {
                process.Refresh();
                video = process.MainWindowHandle;
                if (video == 0) return;
                new WindowInteropHelper(dock).Owner = video;
                controlsUntil = Environment.TickCount64 + 2200;
            }
            if (!IsWindow(video)) { Dispose(); return; }
            SetKeys(GetForegroundWindow() == video);
            UpdateDropSurface();
            var origin = new CursorPoint();
            if (IsIconic(video) || !GetClientRect(video, out var client) || !ClientToScreen(video, ref origin))
            {
                if (dock.IsVisible) dock.Hide();
                if (navigation?.IsVisible == true) navigation.Hide();
                return;
            }
            var now = Environment.TickCount64;
            var scale = Math.Max(96u, GetDpiForWindow(video)) / 96d;
            var center = origin.X + client.Right / 2;
            if (session.Mode == Mode.Desktop && main.desktopId is > 0)
                UpdateNavigation(origin.X, origin.Y + client.Bottom, client.Right, scale, now);
            var nearEdge = GetCursorPos(out var cursor) && Math.Abs(cursor.X - center) < 130 * scale &&
                cursor.Y >= origin.Y && cursor.Y < origin.Y + 26 * scale && GetForegroundWindow() == video;
            var hovering = dock.IsVisible && dock.IsMouseOver;
            if (drawer != null && main.prefs.AutoHideDock)
            {
                if (drawer.IsMouseOver || hovering || exporting || GetAsyncKeyState(1) < 0)
                    drawerUntil = now + 2000;
                else if (now >= drawerUntil || !drawer.IsActive) drawer.Close();
            }
            if (nearEdge || hovering || drawer != null) controlsUntil = now + 1400;
            var showButtons = main.prefs.StreamDock && (!main.prefs.AutoHideDock || now < controlsUntil);
            buttons.Visibility = showButtons ? Visibility.Visible : Visibility.Collapsed;
            bool toast = DateTime.UtcNow < hideMessage;
            if (!(toast || showButtons || main.prefs.PerformanceOverlay))
            {
                if (dock.IsVisible) dock.Hide();
                return;
            }
            message.Visibility = toast ? Visibility.Visible : Visibility.Collapsed;
            performance.Visibility = main.prefs.PerformanceOverlay ? Visibility.Visible : Visibility.Collapsed;
            if (main.prefs.PerformanceOverlay)
                performance.Text = $"{main.fps}   ·   ADB {main.link.Median:0.#} ms";
            if (!dock.IsVisible) dock.Show();
            var handle = new WindowInteropHelper(dock).Handle;
            if (GetWindowRect(handle, out var bounds))
            {
                int x = Math.Max(origin.X, center - (bounds.Right - bounds.Left) / 2);
                int y = origin.Y + (int)(8 * scale);
                if (bounds.Left != x || bounds.Top != y)
                    SetWindowPos(handle, 0, x, y, 0, 0, 0x15); // NOSIZE | NOZORDER | NOACTIVATE
            }
        }

        async Task CheckLock()
        {
            checkingLock = true;
            try
            {
                var policy = await main.adb.Shell(session.Serial, "dumpsys window policy", scope.Token, 4);
                locked = DesktopNavigation.Locked(policy);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException)
            {
                locked = null;
            }
            finally
            {
                nextCheck = Environment.TickCount64 + (locked == null ? 10000 : 2500);
                checkingLock = false;
            }
        }

        void UpdateNavigation(int left, int bottom, int width, double scale, long now)
        {
            var mode = main.prefs.NavigationBar;
            if (mode == "When locked" && !checkingLock && now >= nextCheck) _ = main.Guard(CheckLock);
            if (!(mode == "Always" || mode == "When locked" && locked == true))
            {
                launcher?.Close();
                if (navigation?.IsVisible == true) navigation.Hide();
                return;
            }
            if (navigation == null)
            {
                navigation = new Window
                {
                    Title = "EasyDeX desktop taskbar", WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                    Width = width / scale, Height = 46, Background = Paint("#202127"),
                    Opacity = .96, Content = Taskbar()
                };
                new WindowInteropHelper(navigation).Owner = video;
                navigation.SourceInitialized += (_, _) =>
                    ((HwndSource)PresentationSource.FromVisual(navigation)).AddHook(KeepVideoFocus);
            }
            UpdateStatus(width / scale);
            if (!navigation.IsVisible) navigation.Show();
            var handle = new WindowInteropHelper(navigation).Handle;
            if (!GetWindowRect(handle, out var bounds)) return;
            int height = (int)Math.Round(46 * scale);
            if (bounds.Left != left || bounds.Bottom != bottom || bounds.Right - bounds.Left != width || bounds.Bottom - bounds.Top != height)
                SetWindowPos(handle, 0, left, bottom - height, width, height, 0x14);
        }

        static nint KeepVideoFocus(nint window, int msg, nint wparam, nint lparam, ref bool handled)
        {
            // WM_MOUSEACTIVATE: accept the click without taking typing focus from SDL.
            if (msg != 0x21) return 0;
            handled = true;
            return 3; // MA_NOACTIVATE
        }

        // Only cover SDL during Explorer drags. Normal mouse movement and Android
        // gestures continue going straight to scrcpy without WPF hit testing.
        void UpdateDropSurface()
        {
            if (!IsIconic(video) && GetAsyncKeyState(1) < 0 && GetCursorPos(out var point) &&
                GetWindowRect(video, out var r) && point.X >= r.Left && point.X < r.Right &&
                point.Y >= r.Top && point.Y < r.Bottom)
            {
                var name = new StringBuilder(80);
                GetClassName(GetForegroundWindow(), name, name.Capacity);
                if (name.ToString() is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW")
                {
                    lastDrag = DateTime.UtcNow;
                    if (dropSurface == null)
                    {
                        var label = main.Text($"Drop to copy to Android\n{destination}", 18, main.ink, true);
                        label.HorizontalAlignment = HorizontalAlignment.Center;
                        label.TextAlignment = TextAlignment.Center;
                        var target = main.Card(label);
                        ((StackPanel)target.Child).VerticalAlignment = VerticalAlignment.Center;
                        dropSurface = new Window
                        {
                            Title = "EasyDeX transfer", WindowStyle = WindowStyle.None, ShowActivated = false,
                            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Background = main.surface,
                            Content = target, Opacity = .83
                        };
                        new WindowInteropHelper(dropSurface).Owner = video;
                        AttachDrop(dropSurface, () => destination, target);
                    }
                    if (!dropSurface.IsVisible)
                    {
                        var hwnd = new WindowInteropHelper(dropSurface).EnsureHandle();
                        SetWindowPos(hwnd, 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x14);
                        dropSurface.Show();
                    }
                }
            }
            if (dropSurface?.IsVisible == true && DateTime.UtcNow - lastDrag > TimeSpan.FromMilliseconds(350))
                dropSurface.Hide();
        }

        public void ShowMessage(string text)
        {
            if (disposed) return;
            message.Text = text;
            hideMessage = DateTime.UtcNow.AddSeconds(4);
        }

        void AttachDrop(Window window, Func<string> folder, Border highlight)
        {
            var normal = highlight.Background;
            var hover = window == dock ? Paint("#204D84") : main.soft;
            window.AllowDrop = true;
            void Hover(object sender, DragEventArgs e)
            {
                var valid = e.AllowedEffects.HasFlag(DragDropEffects.Copy) && e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
                highlight.Background = valid ? hover : normal;
                e.Handled = true;
            }
            window.PreviewDragEnter += Hover;
            window.PreviewDragOver += Hover;
            window.PreviewDragLeave += (_,_) => highlight.Background = normal;
            window.PreviewDrop += (_,e) =>
            {
                e.Handled = true;
                highlight.Background = normal;
                e.Effects = DragDropEffects.None;
                if (disposed || main.phone?.Serial != session.Serial || !e.AllowedEffects.HasFlag(DragDropEffects.Copy)) return;
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
                e.Effects = DragDropEffects.Copy;
                var target = folder();
                if (window == dropSurface) window.Hide();
                main.StreamNotice($"Queued {paths.Length} item(s) → {target}");
                _ = main.Guard(() => main.QueuePaths(paths, target));
            };
        }

        void ToggleDrawer()
        {
            if (drawer != null) { drawer.Close(); return; }
            var folder = destination;
            var location = main.Text(folder, 13, main.accent);
            var count = main.Text("Loading…", 12, main.muted);
            var list = new ListBox { Height = 270, SelectionMode = SelectionMode.Extended,
                BorderThickness = new Thickness(0), Background = main.surface, Foreground = main.ink };
            var transfers = new Transfers(main.adb, session.Serial, scope.Token, () => main.transferLimit);
            int ticket = 0;
            async Task Load(string path)
            {
                var request = ++ticket;
                var items = await transfers.List(path);
                if (ticket != request || disposed) return;
                folder = location.Text = path;
                list.ItemsSource = items;
                count.Text = $"{list.Items.Count} items";
            }
            list.MouseDoubleClick += (_,_) =>
            {
                if (list.SelectedItem is Entry { Folder: true } item)
                    _ = main.Guard(() => Load(folder + "/" + Paths.Leaf(item.Name)));
            };
            Point? origin = null;
            list.PreviewMouseLeftButtonDown += (_, e) =>
            {
                origin = null;
                if (e.ClickCount != 1 || e.OriginalSource is not DependencyObject source ||
                    ItemsControl.ContainerFromElement(list, source) is not ListBoxItem row) return;
                origin = e.GetPosition(list);
                if (row.IsSelected && list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None) e.Handled = true;
            };
            list.PreviewMouseLeftButtonUp += (_,_) => origin = null;
            list.PreviewMouseMove += (_, e) =>
            {
                if (origin is not Point start || e.LeftButton != MouseButtonState.Pressed ||
                    (e.GetPosition(list) - start).Length < SystemParameters.MinimumHorizontalDragDistance) return;
                origin = null;
                var selection = list.SelectedItems.Cast<Entry>().ToArray();
                if (selection.Length == 0) return;
                e.Handled = true;
                Mouse.Capture(null);
                exporting = true;
                try
                {
                    new ExplorerDrop(transfers, folder, selection, Path.Combine(Staging, Guid.NewGuid().ToString("N")),
                        m => main.Dispatcher.Invoke(() => { if (!disposed) main.StreamNotice(m); })).Start();
                }
                catch (Exception ex) { main.StreamNotice(ex.Message); }
                finally { exporting = false; }
            };
            var close = main.Btn("✕", () => drawer?.Close());
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.ToolTip = "Close · Esc";
            var body = main.Card(Columns(main.Text("Phone files", 18, main.ink, true), close),
                Row(main.RunBtn("↑ Up", () => Load(folder == "/sdcard" ? folder : folder[..folder.LastIndexOf('/')])),
                    main.RunBtn("Downloads", () => Load("/sdcard/Download")),
                    main.RunBtn("Photos", () => Load("/sdcard/DCIM")),
                    main.RunBtn("Refresh", () => Load(folder))),
                location, list, count, main.Text("Drag to Explorer or drop files here to copy.", 13, main.muted));
            drawer = new Window
            {
                Title = "EasyDeX  ·  Phone files", Content = body, Background = Brushes.Transparent,
                WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Width = 450, SizeToContent = SizeToContent.Height, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize
            };
            new WindowInteropHelper(drawer).Owner = video;
            AttachDrop(drawer, () => folder, body);
            drawerUntil = Environment.TickCount64 + 3000;
            drawer.PreviewKeyDown += (_, e) =>
            {
                drawerUntil = Environment.TickCount64 + 3000;
                if (e.Key == Key.Escape && !exporting) drawer?.Close();
            };
            drawer.Closed += (_,_) => { drawer = null; ticket++; };
            drawer.Show();
            _ = main.Guard(() => Load(folder));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            scope.Cancel();
            scope.Dispose();
            SetKeys(false);
            if (!host.IsDisposed) host.RemoveHook(Hotkey);
            drawer?.Close();
            launcher?.Close();
            navigation?.Close();
            dropSurface?.Close();
            dock.Close();
        }
    }
}
