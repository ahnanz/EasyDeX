using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace EasyDeX;

public partial class MainWindow
{
    record Job(string Serial, string Local, string Remote, Entry Item, bool Upload, bool Cut = false);
    Job[] copied = [];
    readonly Queue<Job> jobs = new();
    readonly List<Job> failed = [];
    readonly List<string> recent = [];
    string? local;
    string remote = "/sdcard/Download";
    CancellationTokenSource? currentCopy;
    bool processing;
    volatile bool paused;
    readonly ProgressBar progressBar = new() { Height = 6, Maximum = 1 };
    readonly TextBlock transferStatus = new() { Text = "Queue empty", TextWrapping = TextWrapping.Wrap };
    Func<Task>? reloadFiles;
    Action? updateQueue;
    ListBox? dragging;
    static string Staging => Path.Combine(Home, "Explorer");
    static void ClearOldDrops()
    {
        if (!Directory.Exists(Staging)) return;
        foreach (var dir in new DirectoryInfo(Staging).EnumerateDirectories())
            if (dir.CreationTimeUtc < DateTime.UtcNow.AddDays(-1) && Guid.TryParse(dir.Name, out _))
                dir.Delete(true);
    }
    string Recent() => recent.Count == 0 ? "No transfers this session." : string.Join("\n", recent.Take(6));

    async Task QueuePaths(string[] paths, string destination)
    {
        var serial = Serial;
        foreach (var path in paths)
        {
            var f = new FileInfo(path);
            bool folder = Directory.Exists(path);
            var parent = Path.GetDirectoryName(path) ?? throw new IOException("Choose a file or folder, not a drive.");
            jobs.Enqueue(new(serial, parent, destination, new(f.Name, folder, folder ? 0 : f.Length), true));
        }
        await ProcessQueue();
    }
    async Task ProcessQueue()
    {
        if (processing) { updateQueue?.Invoke(); return; }
        processing = true;
        updateQueue?.Invoke();
        try
        {
            while (jobs.TryDequeue(out var job) && !Token.IsCancellationRequested)
            {
                currentCopy = CancellationTokenSource.CreateLinkedTokenSource(Token);
                updateQueue?.Invoke();
                var transfers = new Transfers(adb, job.Serial, currentCopy.Token, () => transferLimit,
                    entry => Dispatcher.Invoke(() => transferStatus.Text = $"Verifying SHA-256   ·   {entry.Name}"));
                var start = Stopwatch.StartNew();
                var meter = new TransferMeter();
                long last = 0;
                void Report(Entry entry, long done)
                {
                    if (done == 0) { start.Restart(); last = 0; }
                    var elapsed = start.ElapsedMilliseconds;
                    if (done != 0 && elapsed - last < 250 && done != entry.Bytes) return;
                    last = elapsed;
                    var (rate, eta) = meter.Measure(elapsed, done, entry.Bytes);
                    var speed = rate > 0 ? Entry.Size(rate) + "/s" : "Starting…";
                    var remaining = eta is TimeSpan t ? $"   ·   {t:g} left" : "";
                    Dispatcher.Invoke(() =>
                    {
                        progressBar.Value = entry.Bytes > 0 ? Math.Min(1, (double)done / entry.Bytes) : 0;
                        transferStatus.Text = $"{(job.Upload ? "Sending" : "Receiving")}  {entry.Name}    {progressBar.Value:P0}    " +
                            $"{speed}{remaining}    ·    {jobs.Count} queued";
                    });
                }
                try
                {
                    var token = currentCopy.Token;
                    await Task.Run(() => transfers.Copy(job.Local, job.Remote, job.Item, job.Upload, Report, () => paused, cut: job.Cut));
                    recent.Insert(0, $"{DateTime.Now:t}    {(job.Upload ? "Sent" : "Received")}    {job.Item.Name}");
                }
                catch (Exception ex)
                {
                    failed.Add(job);
                    recent.Insert(0, $"{job.Item.Name}    ·    {ex.Message}");
                }
                finally
                {
                    currentCopy.Dispose();
                    currentCopy = null;
                    updateQueue?.Invoke();
                }
            }
        }
        finally
        {
            processing = paused = false;
            progressBar.Value = 0;
            transferStatus.Text = failed.Count == 0 ? "Queue complete" : $"{failed.Count} incomplete · Retry to copy again";
            StreamNotice(transferStatus.Text);
            updateQueue?.Invoke();
            if (page == "EasyTransfer" && reloadFiles != null) await reloadFiles();
        }
    }

    void Files()
    {
        var generation = view;
        var serial = Serial;
        local ??= prefs.Downloads;
        Directory.CreateDirectory(local);
        var transfers = new Transfers(adb, serial, Token, () => transferLimit);
        ListBox FileList()
        {
            var list = new ListBox { SelectionMode = SelectionMode.Extended, AllowDrop = true,
                ItemTemplate = (DataTemplate)FindResource("TransferRow"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = surface, BorderThickness = new Thickness(0), Foreground = ink };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            return list;
        }
        var pc = FileList();
        var mobile = FileList();
        var left = new TextBox { Text = local };
        var right = new TextBox { Text = remote };
        var preview = new Image { MaxHeight = 140 };
        var video = new MediaElement { MaxHeight = 190, LoadedBehavior = MediaState.Manual, Volume = 0 };
        video.MediaOpened += (_,_) => { video.Position = TimeSpan.FromMilliseconds(250); video.Pause(); };
        video.MediaFailed += (_,_) => Notify("Windows could not preview the video.");
        video.Unloaded += (_,_) => video.Close();
        var fileName = new TextBox();
        bool isPhone = true;
        var windows = new FolderBrowser();
        var galaxy = new FolderBrowser();
        bool Ready() => windows.Current != null && galaxy.Current != null && !windows.Loading && !galaxy.Loading && generation == view;
        Action? refreshActions = null;
        Func<Task>? refreshPC = null, refreshPhone = null;
        var editor = new Border { Visibility = Visibility.Collapsed };
        int previewVersion = 0;
        var media = Card(preview, video);
        ((StackPanel)media.Child).Children.Add(Btn("Close preview", ClearDetails));
        media.Visibility = Visibility.Collapsed;
        void ClearDetails()
        {
            previewVersion++;
            editor.Visibility = media.Visibility = Visibility.Collapsed;
            preview.Source = null;
            video.Close();
        }
        Entry[] Selected(ListBox list) => list.SelectedItems.Cast<Entry>().ToArray();
        async Task MoveAcross(bool send)
        {
            if (!Ready()) throw new IOException("Wait for both folders to open.");
            var entries = Selected(send ? pc : mobile);
            if (entries.Length == 0) throw new IOException("Select files or folders first.");
            foreach (var item in entries) jobs.Enqueue(new(serial, local, remote, item, send));
            await ProcessQueue();
        }
        void CopySelection(bool cut)
        {
            var entries = Selected(isPhone ? mobile : pc);
            if (entries.Length == 0) throw new IOException("Select files first.");
            if (cut && entries.Any(x => x.Folder)) throw new IOException("Cut supports files only. Use Copy for folders.");
            copied = entries.Select(x => new Job(serial, local, remote, x, !isPhone, cut)).ToArray();
            refreshActions?.Invoke();
            Notify($"Selected {entries.Length} for {(cut ? "move" : "copy")}. Navigate the opposite pane, then choose Paste.");
        }
        async Task Paste()
        {
            if (!Ready()) throw new IOException("Wait for both folders to open.");
            if (copied.Length == 0 || copied[0].Serial != serial) throw new IOException("Use Copy or Cut on this connection first.");
            if (copied[0].Cut && MessageBox.Show(this, "Remove original files after verified transfer?", "Move files",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var item in copied) jobs.Enqueue(item.Upload ? item with { Remote = remote } : item with { Local = local });
            if (copied[0].Cut) copied = [];
            refreshActions?.Invoke();
            await ProcessQueue();
        }
        string Child(string name) => isPhone ? remote + "/" + Paths.Leaf(name) : Path.Combine(local, Paths.Leaf(name));
        Entry One()
        {
            var items = Selected(isPhone ? mobile : pc);
            return items.Length == 1 ? items[0] : throw new IOException("Select one item.");
        }
        async Task Edit(string action)
        {
            bool android = isPhone;
            var path = Child(action == "New folder" ? fileName.Text : One().Name);
            if (action == "New folder")
            {
                if (android) await adb.Shell(serial, "mkdir " + Paths.Quote(path), Token);
                else Directory.CreateDirectory(path);
            }
            else if (action == "Rename")
            {
                var next = Child(fileName.Text);
                if (android) await adb.Shell(serial, $"[ ! -e {Paths.Quote(next)} ] && mv -n {Paths.Quote(path)} {Paths.Quote(next)}", Token);
                else if (One().Folder) Directory.Move(path, next);
                else File.Move(path, next);
            }
            else
            {
                if (MessageBox.Show(this, $"Permanently delete {path} and all its contents?", "Delete",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (android) await adb.Shell(serial, "rm -r " + Paths.Quote(path), Token);
                else if (One().Folder) Directory.Delete(path, true);
                else File.Delete(path);
            }
            ClearDetails();
            await (android ? refreshPhone!() : refreshPC!());
        }
        void BeginEdit(bool android, string action)
        {
            ClearDetails();
            isPhone = android;
            if (action == "New folder") (android ? pc : mobile).UnselectAll();
            fileName = new TextBox { Text = action == "Rename" ? One().Name : "" };
            var apply = RunBtn(action == "Rename" ? "Rename" : "Create", () => Edit(action), true);
            apply.IsDefault = true;
            editor.Child = Card(Text($"{action}  ·  {(android ? remote : local)}", 14, ink, true),
                fileName, Row(apply, Btn("Cancel", ClearDetails)));
            editor.Visibility = Visibility.Visible;
            fileName.Focus();
            fileName.SelectAll();
        }
        Border Pane(bool android, ListBox list, TextBox path)
        {
            var browser = android ? galaxy : windows;
            var title = Text(android ? "Phone" : "This PC", 17, ink, true);
            var info = Text("", 12, muted);
            var empty = Text("Opening folder…", 13, muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.IsHitTestVisible = false;
            var search = new TextBox { ToolTip = "Filter this folder by name" };
            var order = "A – Z";
            var sort = Choice(["A – Z", "Z – A", "Largest", "Type"], order, s => { order = s; Filter(); });
            sort.MinWidth = 87;
            void Filter()
            {
                var rows = browser.Filter(search.Text, order);
                list.ItemsSource = rows;
                info.Text = $"{rows.Length} item{(rows.Length == 1 ? "" : "s")}";
                empty.Text = search.Text.Trim() == "" ? "Empty folder · Drop files here" : "No matching files";
                empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (rows.Length > 0) list.ScrollIntoView(rows[0]);
            }
            search.TextChanged += (_,_) => Filter();
            Button Icon(string glyph, string hint, Action run)
            {
                var b = Btn(glyph, run);
                b.FontFamily = new FontFamily("Segoe Fluent Icons");
                b.Padding = new Thickness(8,7,8,7);
                b.ToolTip = hint;
                System.Windows.Automation.AutomationProperties.SetName(b, hint);
                return b;
            }
            var back = Icon("\uE72B", "Back · Alt+Left", () => {});
            var forward = Icon("\uE72A", "Forward · Alt+Right", () => {});
            var star = Icon("\uE734", "Save phone folder", () => {});
            var crumbs = new WrapPanel();
            back.Click += (_,_) => _ = Guard(() => Browse("", -1));
            forward.Click += (_,_) => _ = Guard(() => Browse("", 1));
            string Current() => android ? remote : local;
            Task Up() => Browse(android ? remote == "/sdcard" ? remote : remote[..remote.LastIndexOf('/')]
                : Directory.GetParent(local)?.FullName ?? local);
            var up = Icon("\uE74A", "Parent folder · Backspace", () => _ = Guard(Up));
            var refresh = Icon("\uE72C", "Refresh folder", () => _ = Guard(() => Browse(Current())));
            star.Click += (_,_) =>
            {
                if (!prefs.Folders.Remove(remote)) prefs.Folders.Add(remote);
                Save();
                UpdateStar();
            };
            void UpdateStar()
            {
                bool saved = prefs.Folders.Contains(remote);
                star.Content = saved ? "\uE735" : "\uE734";
                star.ToolTip = saved ? "Remove from saved folders" : "Save phone folder";
            }
            void Breadcrumbs()
            {
                crumbs.Children.Clear();
                var pathParts = new List<(string Name, string Path)>();
                var current = Current();
                while (true)
                {
                    var parent = android ? current == "/sdcard" ? null : current[..current.LastIndexOf('/')]
                        : Directory.GetParent(current)?.FullName;
                    var name = parent == null ? android ? "Storage" : current : Path.GetFileName(current);
                    pathParts.Insert(0, (name, current));
                    if (parent == null) break;
                    current = parent;
                }
                foreach (var (name, target) in pathParts)
                {
                    bool last = target == Current();
                    var button = Btn("", () => _ = Guard(() => Browse(target)));
                    var label = Text(name, 13, last ? ink : accent, last);
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    label.MaxWidth = 125;
                    button.Content = label;
                    button.Padding = new Thickness(5,5,5,5);
                    button.Background = last ? soft : Brushes.Transparent;
                    button.ToolTip = target;
                    crumbs.Children.Add(button);
                    if (!last) crumbs.Children.Add(Text(" › ", 13, muted));
                }
            }
            async Task Browse(string folder, int step = 0)
            {
                if (step < 0 && !browser.CanBack || step > 0 && !browser.CanForward) return;
                if (step == 0)
                {
                    if (!android && !Path.IsPathFullyQualified(folder)) throw new IOException("Enter an absolute PC path.");
                    folder = android ? folder.TrimEnd('/') : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                    if (android) Paths.Quote(folder);
                }
                ClearDetails();
                var previous = browser.Current;
                var pending = browser.Open(folder, p => android ? transfers.List(p) : Task.Run(() => Transfers.Local(p)), step);
                list.IsEnabled = false;
                info.Text = "Loading…";
                refreshActions?.Invoke();
                try
                {
                    if (!await pending || generation != view) return;
                    var current = browser.Current!;
                    if (android) remote = current; else local = current;
                    Breadcrumbs();
                    if (previous != current) search.Clear();
                    Filter();
                }
                catch
                {
                    info.Text = "Could not open folder";
                    if (previous == null) empty.Text = "Folder unavailable · Choose another location";
                    throw;
                }
                finally
                {
                    if (!browser.Loading)
                    {
                        path.Text = Current();
                        path.ToolTip = path.Text;
                        path.CaretIndex = path.Text.Length;
                        back.IsEnabled = browser.CanBack;
                        forward.IsEnabled = browser.CanForward;
                        list.IsEnabled = star.IsEnabled = browser.Current != null;
                        UpdateStar();
                        refreshActions?.Invoke();
                    }
                }
            }
            if (android) refreshPhone = () => Browse(remote); else refreshPC = () => Browse(local);
            Task Go() => Browse(path.Text);
            async Task OpenSelection()
            {
                if (list.SelectedItem is not Entry entry) return;
                if (!entry.Folder) { await MoveAcross(!android); return; }
                await Browse(android ? remote + "/" + Paths.Leaf(entry.Name) : Path.Combine(local,entry.Name));
            }
            list.PreviewKeyDown += (_,e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; _ = Guard(OpenSelection); return; }
                if (e.Key == Key.Back) { e.Handled = true; _ = Guard(Up); return; }
                if (e.Key == Key.System && e.SystemKey is Key.Left or Key.Right)
                {
                    e.Handled = true;
                    _ = Guard(() => Browse("", e.SystemKey == Key.Left ? -1 : 1));
                    return;
                }
                if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.C or Key.X or Key.V)) return;
                e.Handled = true;
                _ = Guard(async () =>
                {
                    if (e.Key == Key.V) await Paste();
                    else { isPhone = android; CopySelection(e.Key == Key.X); }
                });
            };
            list.SelectionChanged += (_,_) =>
            {
                ClearDetails();
                if (list.SelectedItem is not Entry e) { refreshActions?.Invoke(); return; }
                isPhone = android;
                (android ? pc : mobile).UnselectAll();
                refreshActions?.Invoke();
            };
            list.MouseDoubleClick += (_,e) =>
            {
                if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is ListBoxItem)
                    _ = Guard(OpenSelection);
            };
            Point? down = null;
            list.PreviewMouseLeftButtonDown += (_,e) =>
            {
                down = null;
                if (e.OriginalSource is not DependencyObject source ||
                    ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item || e.ClickCount != 1) return;
                down = e.GetPosition(list);
                if (item.IsSelected && list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
                    e.Handled = true;
            };
            list.PreviewMouseLeftButtonUp += (_,_) => down = null;
            list.PreviewMouseMove += (_,e) =>
            {
                if (dragging == null && e.LeftButton == MouseButtonState.Pressed && list.SelectedItem != null &&
                    down is Point origin && (e.GetPosition(list) - origin).Length > SystemParameters.MinimumHorizontalDragDistance)
                {
                    e.Handled = true;
                    down = null;
                    Mouse.Capture(null);
                    dragging = list;
                    var entries = Selected(list);
                    try
                    {
                        if (android)
                            new ExplorerDrop(transfers, remote, entries, Path.Combine(Staging, Guid.NewGuid().ToString("N")),
                                message => Dispatcher.Invoke(() => Notify(message))).Start();
                        else
                        {
                            var data = new DataObject(DataFormats.FileDrop, entries.Select(x => Path.Combine(local, x.Name)).ToArray());
                            DragDrop.DoDragDrop(list, data, DragDropEffects.Copy);
                        }
                    }
                    catch (Exception ex) { Notify(ex.Message); }
                    finally { dragging = null; }
                }
            };
            var quick = Btn("Locations  ▾", () => {});
            quick.Padding = new Thickness(9,5,9,5);
            quick.Click += (_,_) =>
            {
                var menu = new ContextMenu { PlacementTarget = quick, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                void Place(string label, string target)
                {
                    if (string.IsNullOrEmpty(target)) return;
                    var item = new MenuItem { Header = new TextBlock { Text = label }, ToolTip = target };
                    item.Click += (_,_) => _ = Guard(() => Browse(target));
                    menu.Items.Add(item);
                }
                if (android)
                {
                    Place("Internal storage", "/sdcard");
                    Place("Downloads", "/sdcard/Download");
                    Place("Camera", "/sdcard/DCIM/Camera");
                    Place("Pictures", "/sdcard/Pictures");
                    Place("Documents", "/sdcard/Documents");
                    if (prefs.Folders.Count > 0) menu.Items.Add(new Separator());
                    foreach (var dir in prefs.Folders) Place("★  " + dir, dir);
                }
                else
                {
                    Place("Downloads", prefs.Downloads);
                    Place("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                    Place("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                    Place("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
                    menu.Items.Add(new Separator());
                    foreach (var drive in Directory.GetLogicalDrives()) Place(drive, drive);
                }
                menu.IsOpen = true;
            };
            var browse = Icon("\uE8B7", "Choose PC folder", () =>
            {
                var picker = new OpenFolderDialog { InitialDirectory = local };
                if (picker.ShowDialog(this) == true) _ = Guard(() => Browse(picker.FolderName));
            });
            var create = Icon("\uE8F4", "New folder", () => BeginEdit(android, "New folder"));
            var go = Icon("\uE751", "Open path · Enter", () => _ = Guard(Go));
            go.Focusable = false;
            var header = new DockPanel();
            DockPanel.SetDock(info, Dock.Right);
            var device = Text(android ? "\uE8EA" : "\uE7F4", 19, accent);
            device.FontFamily = new FontFamily("Segoe Fluent Icons");
            device.Margin = new Thickness(0,0,9,0);
            Group(header, info, device, title);
            var filter = new DockPanel();
            DockPanel.SetDock(sort, Dock.Right);
            sort.Margin = new Thickness(6,0,0,0);
            var hint = Text("Search this folder", 13, muted);
            hint.Margin = new Thickness(11,0,0,0);
            hint.IsHitTestVisible = false;
            search.TextChanged += (_,_) => hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Group(filter, sort, Group(new Grid(), search, hint));
            var address = new DockPanel { Visibility = Visibility.Collapsed };
            var editPath = Icon("\uE70F", "Type a folder path", () =>
            {
                path.Text = Current();
                address.Visibility = Visibility.Visible;
                path.Focus();
                path.SelectAll();
            });
            path.LostKeyboardFocus += (_,_) => address.Visibility = Visibility.Collapsed;
            path.KeyDown += (_,e) =>
            {
                if (e.Key is not (Key.Enter or Key.Escape)) return;
                e.Handled = true;
                if (e.Key == Key.Enter) _ = Guard(Go);
                address.Visibility = Visibility.Collapsed;
            };
            var trail = new DockPanel();
            DockPanel.SetDock(editPath, Dock.Right);
            Group(trail, editPath, crumbs);
            DockPanel.SetDock(go, Dock.Right);
            go.Margin = new Thickness(6,0,0,0);
            Group(address, go, path);
            go.Click += (_,_) => address.Visibility = Visibility.Collapsed;
            var content = Group(new Grid(), list, empty);
            content.Height = Math.Clamp(ActualHeight - 535, 190, 580);
            var pane = Card(header, Row(back, forward, up, refresh, quick, android ? star : browse, create), trail, address, filter, content);
            pane.Padding = new Thickness(14);
            pane.SizeChanged += (_,_) => content.Height = Math.Clamp(ActualHeight - 535, 190, 580);
            refreshActions += () =>
            {
                create.IsEnabled = browser.Current != null && !browser.Loading;
                pane.BorderBrush = list.SelectedItems.Count > 0 ? accent : edge;
            };
            pane.AllowDrop = true;
            void Highlight(bool enabled)
            {
                pane.BorderBrush = enabled ? accent : edge;
                pane.Background = enabled ? soft : surface;
                title.Text = enabled ? "Drop to copy here" : android ? "Phone" : "This PC";
            }
            bool Accept(DragEventArgs e) => Ready() && e.AllowedEffects.HasFlag(DragDropEffects.Copy) &&
                (dragging != null ? dragging != list : android && e.Data.GetDataPresent(DataFormats.FileDrop));
            void Hover(object sender, DragEventArgs e)
            {
                bool accept = Accept(e);
                e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
                Highlight(accept);
            }
            pane.PreviewDragEnter += Hover;
            pane.PreviewDragOver += Hover;
            pane.PreviewDragLeave += (_,_) => Highlight(false);
            pane.PreviewDrop += (_,e) =>
            {
                Highlight(false);
                e.Handled = true;
                e.Effects = DragDropEffects.None;
                if (!Accept(e)) return;
                e.Effects = DragDropEffects.Copy;
                if (dragging != null) _ = Guard(() => MoveAcross(android));
                else _ = Guard(async () =>
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths)
                        throw new IOException("Explorer did not provide local files. Choose downloaded files or folders.");
                    Notify($"Copying {paths.Length} item(s) to {remote}…");
                    await QueuePaths(paths, remote);
                });
            };
            return pane;
        }
        foreach (var el in new FrameworkElement[] { progressBar, transferStatus })
            if (el.Parent is Panel p) p.Children.Remove(el);
        var recentList = Text(Recent(), 13, muted);
        transferStatus.Foreground = muted;
        var choose = RunBtn("Send other files…", async () =>
        {
            var picker = new OpenFileDialog { Multiselect = true };
            if (picker.ShowDialog() == true) await QueuePaths(picker.FileNames, remote);
        });
        var pause = Btn("Pause", () =>
            {
                if (!processing) return;
                paused = !paused;
                transferStatus.Text = paused ? "Paused" : "Resuming…";
                updateQueue?.Invoke();
            });
        var cancel = Btn("Cancel current", () => currentCopy?.Cancel());
        var clear = Btn("Clear waiting", () => { jobs.Clear(); updateQueue?.Invoke(); });
        var retry = RunBtn("Retry failed", async () =>
                {
                    foreach (var job in failed.Where(x => x.Serial == serial)) jobs.Enqueue(job);
                    failed.RemoveAll(x => x.Serial == serial);
                    await ProcessQueue();
                });
        var queueTools = Row(pause,cancel,clear,retry);
        var history = new Expander { Header = "Transfer history", Content = recentList, Foreground = ink };
        var queue = Card(transferStatus, progressBar, queueTools, history);
        queue.Padding = new Thickness(14,10,14,10);
        updateQueue = () =>
        {
            recentList.Text = Recent();
            pause.Content = paused ? "Resume" : "Pause";
            pause.Visibility = cancel.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = jobs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            retry.Visibility = failed.Any(j => j.Serial == serial) ? Visibility.Visible : Visibility.Collapsed;
            queueTools.Visibility = processing || failed.Any(j => j.Serial == serial) ? Visibility.Visible : Visibility.Collapsed;
            progressBar.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
            history.Visibility = recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            queue.Visibility = processing || recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        var showPreview = RunBtn("Preview", async () =>
                    {
                        int version = ++previewVersion;
                        var entry = One();
                        var path = Child(entry.Name);
                        var extension = Path.GetExtension(path).ToLowerInvariant();
                        preview.Source = null;
                        video.Close();
                        if (!entry.Folder && extension is ".mp4" or ".wmv" or ".mov")
                        {
                            if (isPhone)
                            {
                                if (entry.Bytes > 100000000) throw new IOException("Receive videos above 100 MB before previewing.");
                                var folder = Path.Combine(Staging,Guid.NewGuid().ToString());
                                Directory.CreateDirectory(folder);
                                await transfers.Copy(folder,remote,entry,false,(_,_)=>{},()=>false);
                                path = Path.Combine(folder,entry.Name);
                            }
                            if (generation != view || version != previewVersion) return;
                            video.Source = new Uri(path);
                            media.Visibility = Visibility.Visible;
                            media.BringIntoView();
                            video.Play();
                            return;
                        }
                        if (entry.Folder || entry.Bytes > 25000000 || extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
                            throw new IOException("Choose a PNG, JPG or BMP under 25 MB or an MP4, MOV or WMV video.");
                        using var data = new MemoryStream();
                        if (isPhone) await adb.Run(["-s",serial,"exec-out","cat " + Paths.Quote(path)], Token, binary:data);
                        else data.Write(await File.ReadAllBytesAsync(path, Token));
                        if (generation != view || version != previewVersion) return;
                        data.Position = 0;
                        var image = new BitmapImage();
                        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 360;
                        image.StreamSource = data; image.EndInit();
                        preview.Source = image;
                        media.Visibility = Visibility.Visible;
                        media.BringIntoView();
                    });
        var panes = Columns(Pane(false,pc,left), Pane(true,mobile,right));
        var summary = Text("", 14, ink, true);
        var target = Text("", 13, muted);
        var transfer = Btn("Copy", () => _ = Guard(() => MoveAcross(!isPhone)), true);
        var paste = RunBtn("Paste", Paste);
        var rename = Btn("Rename", () => BeginEdit(isPhone, "Rename"));
        var delete = RunBtn("Delete", () => Edit("Delete"));
        delete.Foreground = Paint("#DF5252");
        var cut = Btn("Cut", () => CopySelection(true));
        var actions = Row(Btn("Copy", () => CopySelection(false)), cut, rename, showPreview, delete);
        foreach (Button b in actions.Children) b.Padding = new Thickness(11,5,11,5);
        var tips = Text("Double-click folders to open them. Double-click files to copy.", 13, muted);
        var details = Group(new Grid(), actions, tips);
        var top = new DockPanel();
        var primary = Row(transfer, paste, choose);
        DockPanel.SetDock(primary, Dock.Right);
        Group(top, primary, Stack(summary,target));
        var toolbar = Card(top,details);
        toolbar.Padding = new Thickness(14,10,10,8);
        refreshActions += () =>
        {
            var selected = Selected(isPhone ? mobile : pc);
            int count = selected.Length;
            var source = isPhone ? "Phone" : "This PC";
            var destination = isPhone ? local : remote;
            summary.Text = count == 0 ? "Select items or drag between folders" :
                $"{source}  ·  {count} selected" + (selected.Any(e => e.Folder) ? "" : $"  ·  {Entry.Size(selected.Sum(e => e.Bytes))}");
            target.Text = count == 0 ? "Choose a destination using Locations." : "To: " + destination;
            target.ToolTip = target.Text;
            target.TextWrapping = TextWrapping.NoWrap;
            target.TextTrimming = TextTrimming.CharacterEllipsis;
            transfer.Content = isPhone ? "← Copy to PC" : "Copy to phone →";
            transfer.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            actions.Visibility = count > 0 ? Visibility.Visible : Visibility.Hidden;
            tips.Visibility = count > 0 ? Visibility.Collapsed : Visibility.Visible;
            transfer.IsEnabled = Ready();
            choose.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            choose.IsEnabled = galaxy.Current != null && !galaxy.Loading;
            choose.ToolTip = "Send to " + remote;
            paste.Visibility = copied.Length > 0 && copied[0].Serial == serial ? Visibility.Visible : Visibility.Collapsed;
            paste.IsEnabled = Ready();
            if (copied.Length > 0) paste.Content = $"Paste {copied.Length} to {(copied[0].Upload ? "phone" : "PC")}";
            cut.IsEnabled = !selected.Any(e => e.Folder);
            rename.IsEnabled = delete.IsEnabled = count == 1;
            showPreview.IsEnabled = count == 1 && !selected[0].Folder;
        };
        reloadFiles = () => Task.WhenAll(Guard(refreshPC!), Guard(refreshPhone!));
        Add(toolbar,editor,media,queue,panes);
        refreshActions();
        updateQueue();
        _ = Guard(reloadFiles);
    }
}
