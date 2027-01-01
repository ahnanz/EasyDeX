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
    readonly TextBlock recentList = new() { TextWrapping = TextWrapping.Wrap };
    Func<Task>? reloadFiles;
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
        if (processing) return;
        processing = true;
        try
        {
            while (jobs.TryDequeue(out var job) && !Token.IsCancellationRequested)
            {
                currentCopy = CancellationTokenSource.CreateLinkedTokenSource(Token);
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
                    recentList.Text = Recent();
                }
            }
        }
        finally
        {
            processing = paused = false;
            progressBar.Value = 0;
            transferStatus.Text = failed.Count == 0 ? "Queue complete" : $"{failed.Count} incomplete · Retry to copy again";
            StreamNotice(transferStatus.Text);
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
        var pc = new ListBox { Height = 255, SelectionMode = SelectionMode.Extended, AllowDrop = true };
        var mobile = new ListBox { Height = 255, SelectionMode = SelectionMode.Extended, AllowDrop = true };
        var left = new TextBox { Text = local };
        var right = new TextBox { Text = remote };
        var preview = new Image { MaxHeight = 140 };
        var video = new MediaElement { MaxHeight = 190, LoadedBehavior = MediaState.Manual, Volume = 0 };
        video.MediaOpened += (_,_) => { video.Position = TimeSpan.FromMilliseconds(250); video.Pause(); };
        video.MediaFailed += (_,_) => Notify("Windows could not preview the video.");
        video.Unloaded += (_,_) => video.Close();
        var fileName = new TextBox { MinWidth = 170 };
        bool isPhone = true;
        int loading = 0;
        async Task Load(string pcPath, string phonePath)
        {
            int ticket = ++loading;
            if (!Path.IsPathFullyQualified(pcPath)) throw new IOException("Enter an absolute PC path.");
            var localRows = await Task.Run(() => Transfers.Local(pcPath));
            var remoteRows = await transfers.List(phonePath);
            if (ticket != loading || view != generation) return;
            left.Text = local = pcPath;
            right.Text = remote = phonePath;
            pc.ItemsSource = localRows;
            mobile.ItemsSource = remoteRows;
            preview.Source = null;
        }
        reloadFiles = () => Load(local, remote);
        Entry[] Selected(ListBox list) => list.SelectedItems.Cast<Entry>().ToArray();
        async Task MoveAcross(bool send)
        {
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
            Notify($"Selected {entries.Length} for {(cut ? "move" : "copy")}. Navigate the opposite pane, then choose Paste.");
        }
        async Task Paste()
        {
            if (copied.Length == 0 || copied[0].Serial != serial) throw new IOException("Use Copy or Cut on this connection first.");
            if (copied[0].Cut && MessageBox.Show(this, "Remove original files after verified transfer?", "Move files",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            foreach (var item in copied) jobs.Enqueue(item.Upload ? item with { Remote = remote } : item with { Local = local });
            if (copied[0].Cut) copied = [];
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
            await Load(local, remote);
        }
        Border Pane(bool android, ListBox list, TextBox path)
        {
            async Task Go() => await Load(left.Text, right.Text.TrimEnd('/'));
            path.KeyDown += (_,e) => { if (e.Key == Key.Enter) _ = Guard(Go); };
            list.GotKeyboardFocus += (_,_) => isPhone = android;
            list.PreviewKeyDown += (_,e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.C or Key.X or Key.V)) return;
                e.Handled = true;
                _ = Guard(async () =>
                {
                    if (e.Key == Key.V) await Paste();
                    else CopySelection(e.Key == Key.X);
                });
            };
            list.SelectionChanged += (_,_) =>
            {
                if (list.SelectedItem is not Entry e) return;
                isPhone = android;
                (android ? pc : mobile).UnselectAll();
                fileName.Text = e.Name;
            };
            list.MouseDoubleClick += (_,_) => _ = Guard(async () =>
            {
                if (list.SelectedItem is not Entry entry) return;
                if (!entry.Folder) { await MoveAcross(!android); return; }
                if (android) await Load(local, remote + "/" + Paths.Leaf(entry.Name));
                else await Load(Path.Combine(local, entry.Name), remote);
            });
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
            var up = RunBtn("↑", () => android ?
                Load(local, remote == "/sdcard" ? remote : remote[..remote.LastIndexOf('/')]) :
                Load(Directory.GetParent(local)?.FullName ?? local, remote));
            var title = Text(android ? "Galaxy" : "This PC", 17, ink, true);
            var pane = Card(title, path,
                Row(up, RunBtn("Go", Go), RunBtn(android ? "← Receive" : "Send →", () => MoveAcross(!android), true)),
                list);
            pane.AllowDrop = true;
            void Highlight(bool enabled)
            {
                pane.BorderBrush = enabled ? accent : edge;
                pane.Background = enabled ? soft : surface;
                title.Text = enabled ? "Drop to copy here" : android ? "Galaxy" : "This PC";
            }
            bool Accept(DragEventArgs e) => generation == view && e.AllowedEffects.HasFlag(DragDropEffects.Copy) &&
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
        foreach (var el in new FrameworkElement[] { progressBar, transferStatus, recentList })
            if (el.Parent is Panel p) p.Children.Remove(el);
        recentList.Text = Recent();
        recentList.Foreground = transferStatus.Foreground = muted;
        Add(Row(RunBtn("Choose files", async () =>
        {
            var picker = new OpenFileDialog { Multiselect = true };
            if (picker.ShowDialog() == true) await QueuePaths(picker.FileNames, remote);
        }), Btn("☆  Folder", () =>
        {
            if (!prefs.Folders.Remove(remote)) prefs.Folders.Add(remote);
            Save(); Navigate(page);
        }), Choice(prefs.Folders, remote, dir => _ = Guard(() => Load(local, dir)))),
            Columns(Pane(false,pc,left), Pane(true,mobile,right)),
            Row(Btn("Copy", () => CopySelection(false)), Btn("Cut", () => CopySelection(true)), RunBtn("Paste", Paste)),
            Card(transferStatus, progressBar, Row(Btn("Pause / resume", () =>
            {
                if (!processing) return;
                paused = !paused;
                transferStatus.Text = paused ? "Paused" : "Resuming…";
            }), Btn("Cancel current", () => currentCopy?.Cancel()), Btn("Clear queue", jobs.Clear),
                RunBtn("Retry", async () =>
                {
                    foreach (var job in failed.Where(x => x.Serial == serial)) jobs.Enqueue(job);
                    failed.RemoveAll(x => x.Serial == serial);
                    await ProcessQueue();
                })), recentList),
            Card(Text("File actions", 16, ink, true), Text("Select a pane, then enter a name to rename or create a folder. Double-click files to copy.", 13, muted),
                fileName, Row(RunBtn("New folder", () => Edit("New folder")), RunBtn("Rename", () => Edit("Rename")),
                    RunBtn("Delete", () => Edit("Delete")), RunBtn("Preview", async () =>
                    {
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
                            video.Source = new Uri(path);
                            video.Play();
                            return;
                        }
                        if (entry.Folder || entry.Bytes > 25000000 || extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
                            throw new IOException("Choose a PNG, JPG or BMP under 25 MB or an MP4, MOV or WMV video.");
                        using var data = new MemoryStream();
                        if (isPhone) await adb.Run(["-s",serial,"exec-out","cat " + Paths.Quote(path)], Token, binary:data);
                        else data.Write(await File.ReadAllBytesAsync(path, Token));
                        data.Position = 0;
                        var image = new BitmapImage();
                        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 360;
                        image.StreamSource = data; image.EndInit();
                        preview.Source = image;
                    })), preview, video));
        _ = Guard(reloadFiles);
    }
}
