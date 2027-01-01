using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Threading;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace EasyDeX;

[ComVisible(true), Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDropSource
{
    [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escape, uint keys);
    [PreserveSig] int GiveFeedback(uint effect);
}

// Windows Shell virtual files: descriptors enumerate relative paths, and the
// lindex of FileContents selects which verified file to open as an IStream.
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
sealed class ExplorerDrop : ComData, IDropSource
{
    const int InvalidFormat = unchecked((int)0x80040064);
    const int NotImplemented = unchecked((int)0x80004001);
    static readonly short Descriptor = unchecked((short)DataFormats.GetDataFormat("FileGroupDescriptorW").Id);
    static readonly short Contents = unchecked((short)DataFormats.GetDataFormat("FileContents").Id);
    readonly Transfers transfers;
    readonly string staging;
    readonly Action<string> status;
    readonly Lazy<Task<List<Export>>> manifest;
    readonly Dictionary<int, Task<string>> files = new();
    record Export(string Name, string Source, Entry Entry);

    public ExplorerDrop(Transfers transfers, string remote, Entry[] entries, string staging, Action<string> status)
    {
        this.transfers = transfers;
        this.staging = staging;
        this.status = status;
        manifest = new(() => Task.Run(async () =>
        {
            List<Export> items = [];
            async Task Visit(string parent, string relative, Entry[] children)
            {
                foreach (var child in children)
                {
                    var path = Path.Combine(relative, Paths.Leaf(child.Name));
                    if (path.Length >= 260 || items.Count >= 50000)
                        throw new IOException("Selection exceeds Explorer limits. Use Receive instead.");
                    items.Add(new(path, parent, child));
                    if (!child.Folder) continue;
                    var source = parent + "/" + child.Name;
                    await Visit(source, path, await transfers.List(source));
                }
            }
            await Visit(remote, "", entries);
            return items;
        }));
    }

    [DllImport("ole32.dll")]
    static extern int DoDragDrop(ComData data, IDropSource source, uint allowed, out uint effect);
    [DllImport("shell32.dll")]
    static extern int SHCreateStdEnumFmtEtc(uint count, [In] FORMATETC[] formats, out IEnumFORMATETC result);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHCreateStreamOnFileW(string path, uint mode, out IntPtr stream);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]
    static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalFree(IntPtr memory);

    public void Start() => Marshal.ThrowExceptionForHR(DoDragDrop(this, this, 1, out _));
    public int QueryContinueDrag(bool escape, uint keys) => escape ? 0x40101 : (keys & 1) == 0 ? 0x40100 : 0;
    public int GiveFeedback(uint effect) => 0x40102;

    static FORMATETC Format(short id, TYMED medium) => new()
    { cfFormat = id, dwAspect = DVASPECT.DVASPECT_CONTENT, tymed = medium, lindex = -1 };

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw new COMException(null, NotImplemented);
        FORMATETC[] formats = [Format(Descriptor, TYMED.TYMED_HGLOBAL), Format(Contents, TYMED.TYMED_ISTREAM)];
        Marshal.ThrowExceptionForHR(SHCreateStdEnumFmtEtc((uint)formats.Length, formats, out var result));
        return result;
    }
    public int QueryGetData(ref FORMATETC f) =>
        (f.cfFormat == Descriptor && f.tymed.HasFlag(TYMED.TYMED_HGLOBAL)) ||
        (f.cfFormat == Contents && f.tymed.HasFlag(TYMED.TYMED_ISTREAM)) ? 0 : InvalidFormat;

    static T Await<T>(Task<T> task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            task.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }

    async Task<string> Download(Export item, int index)
    {
        var folder = Path.Combine(staging, index.ToString());
        Directory.CreateDirectory(folder);
        await transfers.Copy(folder, item.Source, item.Entry, false, (_, _) => {}, () => false);
        return Path.Combine(folder, item.Entry.Name);
    }

    public void GetData(ref FORMATETC f, out STGMEDIUM medium)
    {
        medium = default;
        if (QueryGetData(ref f) != 0) throw new COMException(null, InvalidFormat);
        try
        {
            var items = Await(manifest.Value);
            if (f.cfFormat == Descriptor)
            {
                medium.tymed = TYMED.TYMED_HGLOBAL;
                medium.unionmember = Describe(items);
                return;
            }
            int index = f.lindex == -1 && items.Count == 1 ? 0 : f.lindex;
            if ((uint)index >= (uint)items.Count || items[index].Entry.Folder)
                throw new COMException(null, unchecked((int)0x80040068));
            if (!files.TryGetValue(index, out var file))
            {
                var item = items[index];
                status("Preparing for Explorer: " + item.Name);
                files[index] = file = Task.Run(() => Download(item, index));
            }
            // STGM_READ | STGM_SHARE_DENY_WRITE; Explorer owns the returned reference.
            Marshal.ThrowExceptionForHR(SHCreateStreamOnFileW(Await(file), 0x20, out var stream));
            medium.tymed = TYMED.TYMED_ISTREAM;
            medium.unionmember = stream;
            status("Verified for Explorer: " + items[index].Name);
        }
        catch (Exception ex) when (ex is not COMException)
        {
            status("Export failed: " + ex.Message);
            throw new COMException(ex.Message, unchecked((int)0x80004005));
        }
    }

    static IntPtr Describe(List<Export> items)
    {
        // FILEGROUPDESCRIPTORW: count followed by packed 592-byte FILEDESCRIPTORW records.
        var memory = GlobalAlloc(0x42, (nuint)(4 + items.Count * 592));
        var buffer = GlobalLock(memory);
        if (buffer == IntPtr.Zero) { GlobalFree(memory); throw new OutOfMemoryException(); }
        try
        {
            Marshal.WriteInt32(buffer, items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var p = buffer + 4 + i * 592;
                Marshal.WriteInt32(p, 0, item.Entry.Folder ? 0x4004 : 0x4044);
                Marshal.WriteInt32(p, 36, item.Entry.Folder ? 16 : 128);
                Marshal.WriteInt32(p, 64, (int)(item.Entry.Bytes >> 32));
                Marshal.WriteInt32(p, 68, (int)item.Entry.Bytes);
                Marshal.Copy(item.Name.ToCharArray(), 0, p + 72, item.Name.Length);
            }
        }
        catch { GlobalUnlock(memory); GlobalFree(memory); throw; }
        GlobalUnlock(memory);
        return memory;
    }
    public void GetDataHere(ref FORMATETC f, ref STGMEDIUM m) => throw new COMException(null, NotImplemented);
    public int GetCanonicalFormatEtc(ref FORMATETC input, out FORMATETC output) { output = default; return 0x40130; }
    public void SetData(ref FORMATETC f, ref STGMEDIUM m, bool release) => throw new COMException(null, NotImplemented);
    public int DAdvise(ref FORMATETC f, ADVF flags, IAdviseSink sink, out int connection) { connection = 0; return NotImplemented; }
    public void DUnadvise(int connection) => throw new COMException(null, NotImplemented);
    public int EnumDAdvise(out IEnumSTATDATA? result) { result = null; return NotImplemented; }
}
