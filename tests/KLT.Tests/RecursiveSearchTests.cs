namespace KLT.Tests;

using System.IO;
using System.Threading;
using KLT.Application.Explorer;
using Xunit;

public class RecursiveSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KuLT-search-" + Guid.NewGuid().ToString("N"));

    public RecursiveSearchTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    private string MakeDir(params string[] parts)
    {
        string path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(path);
        return path;
    }

    private string MakeFile(params string[] parts)
    {
        string path = Path.Combine(new[] { _root }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void FindsMatchesInNestedFolders()
    {
        MakeFile("Library", "Samples", "Drums", "Kick_mic1.wav");
        MakeFile("Library", "Samples", "Drums", "Snare_mic1.wav");
        MakeFile("Library", "Instruments", "Kick.nki");

        var result = RecursiveSearchService.Search(Path.Combine(_root, "Library"), "kick");

        Assert.False(result.IsTruncated);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, item => Assert.Contains("kick", item.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Items, item => item.Kind == ItemKind.NkiFile);
        Assert.Contains(result.Items, item => item.Kind == ItemKind.AudioFile);
    }

    [Fact]
    public void MatchesFolderNamesAndReportThemAsDirectories()
    {
        MakeDir("Library", "Kick Samples");

        var result = RecursiveSearchService.Search(_root, "kick samples");

        Assert.Single(result.Items);
        Assert.True(result.Items[0].IsDirectory);
        Assert.Equal(ItemKind.Directory, result.Items[0].Kind);
    }

    [Fact]
    public void SkipsHiddenFoldersAndFiles()
    {
        MakeFile("Library", "visible_kick.wav");
        string hiddenDir = MakeDir("Library", "hidden");
        MakeFile("Library", "hidden", "hidden_kick.wav");
        MakeFile("Library", "secret_kick.wav");

        DirectoryInfo hidden = new(hiddenDir);
        hidden.Attributes |= FileAttributes.Hidden;

        FileInfo hiddenFile = new(Path.Combine(_root, "Library", "secret_kick.wav"));
        hiddenFile.Attributes |= FileAttributes.Hidden;

        var result = RecursiveSearchService.Search(Path.Combine(_root, "Library"), "kick");

        Assert.Single(result.Items);
        Assert.Equal("visible_kick.wav", result.Items[0].Name);
    }

    [Fact]
    public void StopsAtTheLimitAndFlagsTruncation()
    {
        for (int i = 0; i < 12; i++)
        {
            MakeFile("Library", "match_" + i + ".wav");
        }

        var result = RecursiveSearchService.Search(Path.Combine(_root, "Library"), "match", maxResults: 5);

        Assert.True(result.IsTruncated);
        Assert.Equal(5, result.Items.Count);
    }

    [Fact]
    public void ClassifiesArchivesLikeTheFolderListing()
    {
        MakeFile("Library", "The Pulse.nkx");

        var result = RecursiveSearchService.Search(_root, "pulse");

        Assert.Single(result.Items);
        Assert.Equal(ItemKind.NkxArchive, result.Items[0].Kind);
        Assert.True(result.Items[0].IsArchive);
    }

    [Fact]
    public async Task StopsWhenCancelled()
    {
        MakeFile("Library", "kick.wav");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RecursiveSearchService.SearchAsync(_root, "kick", cancellationToken: cts.Token));
    }

    [Fact]
    public void ReturnsNothingForAnEmptyQueryOrAMissingFolder()
    {
        MakeFile("Library", "kick.wav");

        Assert.Empty(RecursiveSearchService.Search(_root, "   ").Items);
        Assert.Empty(RecursiveSearchService.Search(Path.Combine(_root, "nope"), "kick").Items);
        Assert.Empty(RecursiveSearchService.Search(_root, "kick", maxResults: 0).Items);
    }
}
