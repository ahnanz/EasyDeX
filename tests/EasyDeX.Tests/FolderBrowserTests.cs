using EasyDeX.Core;
using Xunit;

public class FolderBrowserTests
{
    static Task<Entry[]> Read(string path) => Task.FromResult(new[] { new Entry(path, false, 3) });

    [Fact]
    public async Task HistorySurvivesFailureAndRefreshButBranchesOnFreshNavigation()
    {
        var pane = new FolderBrowser();
        await pane.Open("first", Read);
        await pane.Open("second", Read);
        await pane.Open("", Read, -1);
        await pane.Open("first", Read);
        await Assert.ThrowsAsync<IOException>(() => pane.Open("missing", _ => throw new IOException()));
        Assert.True(pane.CanForward);
        Assert.False(pane.Loading);
        Assert.Equal("first", pane.Current);
        await pane.Open("third", Read);
        Assert.False(pane.CanForward);
        await pane.Open("", Read, -1);
        await pane.Open("", Read, 1);
        Assert.Equal("third", pane.Current);
    }

    [Fact]
    public async Task SlowListingCannotReplaceNewDestination()
    {
        var pane = new FolderBrowser();
        var slow = new TaskCompletionSource<Entry[]>();
        var pending = pane.Open("old", _ => slow.Task);
        await pane.Open("new", Read);
        slow.SetResult([]);
        Assert.False(await pending);
        Assert.Equal("new", Assert.Single(pane.Filter("", "Type")).Name);
        Assert.False(pane.CanBack);
    }

    [Fact]
    public async Task SearchAndSortKeepFoldersFirstAndDoNotDiscardItems()
    {
        var pane = new FolderBrowser();
        await pane.Open("files", _ => Task.FromResult<Entry[]>([
            new("IMG.jpg", false, 1), new("img folder", true, 0), new("img.png", false, 9), new("note.txt", false, 4)]));
        Assert.Equal(["img folder", "img.png", "IMG.jpg"], pane.Filter(" Img ", "Largest").Select(e => e.Name));
        Assert.Equal(4, pane.Filter("", "A – Z").Length);
    }
}
