namespace KLT.Tests;

using KLT.Application.Explorer;
using Xunit;

/// <summary>
/// The grid displays formatted sizes ("1,2 Mo"), so sorting those strings puts 900 Ko after
/// 1,2 Mo. These keys are what the "Size" and "Packed" columns sort on instead.
/// </summary>
public class ExplorerSortingTests
{
    [Fact]
    public void SizeSortKeyFollowsTheByteCountNotTheFormattedText()
    {
        var folder = new ExplorerItem { Name = "Samples", FullPath = @"C:\Samples", Kind = ItemKind.Directory, IsDirectory = true };
        var small = new ExplorerItem { Name = "kick.wav", FullPath = @"C:\Samples\kick.wav", Kind = ItemKind.AudioFile, Size = 900_000 };
        var large = new ExplorerItem { Name = "snare.wav", FullPath = @"C:\Samples\snare.wav", Kind = ItemKind.AudioFile, Size = 1_200_000 };

        Assert.Equal(-1, folder.SizeSortKey);
        Assert.Equal(900_000, small.SizeSortKey);
        Assert.Equal(1_200_000, large.SizeSortKey);

        var ordered = new[] { large, folder, small }.OrderBy(i => i.SizeSortKey).ToList();

        Assert.Equal(new[] { "Samples", "kick.wav", "snare.wav" }, ordered.Select(i => i.Name));
    }

    [Fact]
    public void PackedSizeSortKeyIsMinusOneWhenTheEntryHasNoPackedSize()
    {
        var entry = new ExplorerItem { Name = "a.nkx", FullPath = @"C:\a.nkx", Kind = ItemKind.NkxArchive, Size = 10, PackedSize = 4 };
        var other = new ExplorerItem { Name = "b.nkx", FullPath = @"C:\b.nkx", Kind = ItemKind.NkxArchive, Size = 10 };

        Assert.Equal(4, entry.PackedSizeSortKey);
        Assert.Equal(-1, other.PackedSizeSortKey);
        Assert.True(other.PackedSizeSortKey < entry.PackedSizeSortKey);
    }

    [Fact]
    public void FormattedSizesStillShowTheHumanReadableText()
    {
        var item = new ExplorerItem { Name = "big.wav", FullPath = @"C:\big.wav", Kind = ItemKind.AudioFile, Size = 1_572_864 };

        // The separator follows the UI culture ("1,5 MB" in French), which is exactly why the
        // formatted text cannot be used as a sort key.
        Assert.Equal(1.5m.ToString("0.##") + " MB", item.FormattedSize);
    }
}
