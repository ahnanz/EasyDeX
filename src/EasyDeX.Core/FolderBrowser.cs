namespace EasyDeX.Core;

// Each pane owns its history. Only commit a location after the directory read succeeds.
public sealed class FolderBrowser
{
    readonly List<string> history = [];
    int index = -1;
    int request;
    Entry[] rows = [];
    public string? Current => index < 0 ? null : history[index];
    public bool CanBack => index > 0;
    public bool CanForward => index + 1 < history.Count;
    public bool Loading { get; private set; }

    public async Task<bool> Open(string path, Func<string,Task<Entry[]>> read, int step = 0)
    {
        var target = index + step;
        if (step != 0) path = history[target];
        int version = ++request;
        Loading = true;
        try
        {
            var result = await read(path);
            if (version != request) return false;
            if (step != 0) index = target;
            else if (Current != path)
            {
                history.RemoveRange(index + 1, history.Count - index - 1);
                history.Add(path);
                index++;
            }
            rows = result;
            return true;
        }
        catch when (version != request) { return false; }
        finally { if (version == request) Loading = false; }
    }

    public Entry[] Filter(string query, string order)
    {
        var search = query.Trim();
        var items = rows.Where(e => e.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Folder);
        return (order switch
        {
            "Largest" => items.ThenByDescending(e => e.Bytes).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),
            "Z – A" => items.ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase),
            "Type" => items.ThenBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),
            _ => items.ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
        }).ToArray();
    }
}
