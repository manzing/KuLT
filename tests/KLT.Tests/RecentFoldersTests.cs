namespace KLT.Tests;

using System.IO;
using System.Collections.Generic;
using KLT.Application.Explorer;
using Xunit;

public class RecentFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KuLT-recent-" + Guid.NewGuid().ToString("N"));

    public RecentFoldersTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string MakeFolder(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void AddPutsTheFolderFirst()
    {
        string first = MakeFolder("first");
        string second = MakeFolder("second");

        var list = RecentFolders.Add(null, first);
        list = RecentFolders.Add(list, second);

        Assert.Equal(new[] { second, first }, list);
    }

    [Fact]
    public void AddMovesAnExistingFolderToTheFrontWithoutDuplicatingIt()
    {
        string a = MakeFolder("a");
        string b = MakeFolder("b");

        var list = new List<string> { a, b };
        list = RecentFolders.Add(list, a);

        Assert.Equal(new[] { a, b }, list);
    }

    [Fact]
    public void AddIgnoresCaseWhenDetectingDuplicates()
    {
        string folder = MakeFolder("CaseTest");

        var list = RecentFolders.Add(new[] { folder.ToUpperInvariant() }, folder.ToLowerInvariant());

        Assert.Single(list);
    }

    [Fact]
    public void AddCapsTheList()
    {
        var folders = Enumerable.Range(0, 20).Select(i => MakeFolder("f" + i)).ToList();

        var list = new List<string>();
        foreach (string folder in folders)
        {
            list = RecentFolders.Add(list, folder, capacity: 5);
        }

        Assert.Equal(5, list.Count);
        Assert.Equal(folders[19], list[0]);
    }

    [Fact]
    public void AddRefusesArchivesMissingFoldersAndPlainFiles()
    {
        string archive = Path.Combine(_root, "library.nkx");
        File.WriteAllText(archive, "not an archive");

        string nested = MakeFolder("nested");
        string plainFile = Path.Combine(nested, "readme.txt");
        File.WriteAllText(plainFile, "x");

        string missing = Path.Combine(_root, "does-not-exist");

        Assert.Empty(RecentFolders.Add(null, archive));
        Assert.Empty(RecentFolders.Add(null, missing));
        Assert.Empty(RecentFolders.Add(null, plainFile));
        Assert.Empty(RecentFolders.Add(null, string.Empty));
    }

    [Fact]
    public void PruneDropsFoldersThatDisappeared()
    {
        string kept = MakeFolder("kept");
        string removed = MakeFolder("removed");

        var list = new List<string> { kept, removed };
        Directory.Delete(removed, recursive: true);

        var pruned = RecentFolders.Prune(list);

        Assert.Equal(new[] { kept }, pruned);
    }

    [Fact]
    public void AddNeverProbesTheRememberedFolders()
    {
        string gone = MakeFolder("gone");
        Directory.Delete(gone, recursive: true);

        var updated = RecentFolders.Add(new List<string> { gone }, MakeFolder("current"));

        // Purging is Prune's job, done once when the list is loaded: a navigation must not hit
        // the disk for every remembered entry.
        Assert.Equal(2, updated.Count);
        Assert.Equal("current", Path.GetFileName(updated[0]));
    }

    [Fact]
    public void ShouldRememberRequiresEitherAnOperationOrARealStay()
    {
        Assert.False(RecentFolders.ShouldRemember(TimeSpan.FromSeconds(59), operationPerformed: false));
        Assert.True(RecentFolders.ShouldRemember(TimeSpan.FromSeconds(60), operationPerformed: false));
        Assert.True(RecentFolders.ShouldRemember(TimeSpan.Zero, operationPerformed: true));
    }

    [Fact]
    public void SameAsIsOrderSensitiveAndIgnoresCase()
    {
        string a = MakeFolder("a");
        string b = MakeFolder("b");

        Assert.True(RecentFolders.SameAs(new List<string> { a, b }, new List<string> { a, b }));
        Assert.True(RecentFolders.SameAs(new List<string> { a }, new List<string> { a.ToUpperInvariant() }));
        Assert.False(RecentFolders.SameAs(new List<string> { a, b }, new List<string> { b, a }));
        Assert.False(RecentFolders.SameAs(null, new List<string> { a }));
        Assert.True(RecentFolders.SameAs(null, null));
    }
}
