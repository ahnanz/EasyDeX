using System.Windows.Threading;

namespace EasyDeX;

// Explorer requests real file paths on drop. Materialize only when it asks
// for FileDrop; internal pane-to-pane drags go directly through the queue.
sealed class ExplorerDrop(Func<Task<string[]>> download, Action<string> notify) : IDataObject
{
    Task<string[]>? files;
    public string[] GetFormats(bool autoConvert) => [DataFormats.FileDrop];
    public string[] GetFormats() => GetFormats(false);
    public bool GetDataPresent(string format, bool autoConvert) => format == DataFormats.FileDrop;
    public bool GetDataPresent(string format) => GetDataPresent(format, false);
    public bool GetDataPresent(Type format) => format == typeof(string[]);
    public object GetData(Type format) => GetData(format == typeof(string[]) ? DataFormats.FileDrop : "");
    public object GetData(string format) => GetData(format, false);
    public object GetData(string format, bool autoConvert)
    {
        if (!GetDataPresent(format)) return null!;
        try
        {
            files ??= download();
            if (!files.IsCompleted)
            {
                var frame = new DispatcherFrame();
                files.GetAwaiter().OnCompleted(() => frame.Continue = false);
                Dispatcher.PushFrame(frame);
            }
            return files.GetAwaiter().GetResult();
        }
        catch (Exception ex) { notify(ex.Message); return Array.Empty<string>(); }
    }
    public void SetData(object data) => throw new NotSupportedException();
    public void SetData(Type format, object data) => throw new NotSupportedException();
    public void SetData(string format, object data) => throw new NotSupportedException();
    public void SetData(string format, object data, bool autoConvert) => throw new NotSupportedException();
}
