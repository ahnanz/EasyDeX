using System.Text;
using System.Windows.Input;

namespace EasyDeX;

public partial class MainWindow
{
    CancellationTokenSource? shellSession;

    void AndroidShell()
    {
        var serial = Serial;
        var output = new TextBox
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), Height = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Paint("#101826"), Foreground = Paint("#E0EAFB"), Padding = new Thickness(10),
            Template = (ControlTemplate)FindResource("TerminalSurface"),
            SelectionBrush = Paint("#4075BA"), SelectionTextBrush = Brushes.White, IsUndoEnabled = false
        };
        var input = new TextBox { FontFamily = output.FontFamily, IsEnabled = false };
        var scope = CancellationTokenSource.CreateLinkedTokenSource(Token);
        shellSession = scope;
        StreamWriter? writer = null;
        void Print(string text)
        {
            output.AppendText(text);
            if (output.Text.Length > 100000) output.Text = output.Text[^80000..];
            output.ScrollToEnd();
        }
        async Task Send()
        {
            if (writer == null || shellSession != scope || scope.IsCancellationRequested || phone?.Serial != serial) return;
            var line = input.Text;
            input.Clear();
            input.Focus();
            Print("$ " + line + "\n");
            await writer.WriteLineAsync(line);
        }
        input.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await Guard(Send);
        };
        var stop = Btn("Stop shell", () => scope.Cancel());
        Add(Card(Text("ADB shell  ·  " + serial, 17, ink, true),
            Text("Commands run on the selected phone. Try pwd or getprop ro.build.version.release. Leaving this page ends the shell.", 13, muted),
            output, input, Row(RunBtn("Send ↵", Send, true), stop, Btn("Restart", () => Navigate(page)), Btn("Clear", output.Clear))));
        _ = Guard(Run);

        async Task Run()
        {
            using (scope)
            try
            {
                var info = Bridge.Command(adb.Adb, ["-s", serial, "shell", "-T", "sh"]);
                info.RedirectStandardInput = true;
                info.StandardInputEncoding = new UTF8Encoding(false);
                using var process = Process.Start(info) ?? throw new IOException("Could not start Android shell.");
                using var registration = scope.Token.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(); }
                    catch (InvalidOperationException) { }
                });
                writer = process.StandardInput;
                writer.NewLine = "\n";
                writer.AutoFlush = true;
                input.IsEnabled = true;
                input.Focus();
                async Task Read(StreamReader stream)
                {
                    var buffer = new char[4096];
                    int count;
                    while ((count = await stream.ReadAsync(buffer.AsMemory())) > 0)
                    {
                        Print(new string(buffer, 0, count));
                        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                await Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError), process.WaitForExitAsync());
            }
            finally
            {
                if (shellSession == scope) shellSession = null;
                writer = null;
                input.IsEnabled = stop.IsEnabled = false;
                Print("\nShell closed.\n");
            }
        }
    }
}
