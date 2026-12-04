namespace KLT.Tests;

using System.IO;
using System.Text;
using KLT.Application.Audio;
using KLT.Application.Conversion;
using KLT.Application.Explorer;
using KLT.Application.Nicnt;
using Xunit;

public class RobustnessTests
{
    [Fact]
    public void Breadcrumbs_HandleUncPaths()
    {
        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = @"\\server\share\music" });

        var crumbs = service.GetBreadcrumbs();

        Assert.Contains(crumbs, b => b.Label == "server");
        Assert.Contains(crumbs, b => b.Label == "share" && b.TargetLocation.DiskPath == @"\\server\share");
        Assert.Contains(crumbs, b => b.Label == "music" && b.IsCurrent);
    }

    [Fact]
    public void InspectWav_HandlesOddSizedChunkPadding()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));

            // Odd-sized chunk: RIFF pads it with one byte, and the parser must skip that padding.
            writer.Write(Encoding.ASCII.GetBytes("junk"));
            writer.Write(3);
            writer.Write(new byte[] { 1, 2, 3 });
            writer.Write((byte)0);

            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(44100);
            writer.Write(88200);
            writer.Write((short)2);
            writer.Write((short)16);

            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(200);
            writer.Write(new byte[200]);
        }

        stream.Position = 0;
        var metadata = AudioInspector.InspectWavStream(stream);

        Assert.NotNull(metadata);
        Assert.Equal("WAV (PCM)", metadata!.Format);
        Assert.Equal(1, metadata.Channels);
        Assert.Equal(100UL, metadata.TotalSamples);
    }

    [Fact]
    public async Task ConvertLibrary_RejectsDestinationNestedInsideSource()
    {
        string root = Path.Combine(Path.GetTempPath(), $"KLT_Nested_{Guid.NewGuid():N}");
        string source = Path.Combine(root, "library");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "note.txt"), "x");

        try
        {
            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = source,
                DestinationDirectory = Path.Combine(source, "converted")
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConvertLibraryAsync(options));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void GenerateAvailableSnpid_NeverHandsOutTheSameCodeTwice()
    {
        var service = new SnpidCollisionService();

        var first = service.GenerateAvailableSnpid();
        var second = service.GenerateAvailableSnpid();

        Assert.NotEqual(first, second, StringComparer.OrdinalIgnoreCase);
    }
}
