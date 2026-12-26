namespace KLT.Tests;

using System.IO;
using System.Text;
using Path = System.IO.Path;
using KLT.Application.Audio;
using KLT.Application.Explorer;
using KLT.Application.Inspector;
using KLT.Application.Nki;
using Xunit;

public class InspectorTests
{
    private static readonly string TestSamplesDir =
        Environment.GetEnvironmentVariable("KULT_TEST_SAMPLES") ?? string.Empty;

    [Fact]
    public void NkiInspectorDetectsVersionInUtf16Header()
    {
        // Build synthetic 4KB buffer with version at preferred offset 389
        byte[] buffer = new byte[4096];
        byte[] verBytes = Encoding.Unicode.GetBytes("7.10.1.0");
        Array.Copy(verBytes, 0, buffer, 389, verBytes.Length);

        using var ms = new MemoryStream(buffer);
        var meta = NkiInspector.Inspect(ms, "Test.nki");

        Assert.True(meta.IsRecognized);
        Assert.Equal("7.10.1.0", meta.Version);
        Assert.Equal("Kontakt 7.10.1.0", meta.FormattedVersion);
    }

    [Fact]
    public void AudioInspectorParsesWavStreamCorrectly()
    {
        // Synthetic 1-second 44.1kHz 16-bit Stereo PCM WAV
        uint sampleRate = 44100;
        ushort channels = 2;
        ushort bitsPerSample = 16;
        uint numSamples = 44100;
        uint dataSize = numSamples * channels * (uint)(bitsPerSample / 8);

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        // RIFF header
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write((uint)(36 + dataSize));
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));

        // fmt chunk
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16u);
        bw.Write((ushort)1); // PCM
        bw.Write((ushort)channels);
        bw.Write((uint)sampleRate);
        bw.Write((uint)(sampleRate * channels * (bitsPerSample / 8)));
        bw.Write((ushort)(channels * (bitsPerSample / 8)));
        bw.Write((ushort)bitsPerSample);

        // data chunk
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataSize);
        bw.Write(new byte[dataSize]);

        bw.Flush();
        ms.Seek(0, SeekOrigin.Begin);

        var meta = AudioInspector.InspectWavStream(ms);
        Assert.NotNull(meta);
        Assert.Equal("WAV (PCM)", meta.Format);
        Assert.Equal(channels, meta.Channels);
        Assert.Equal(sampleRate, meta.SampleRate);
        Assert.Equal(bitsPerSample, meta.BitsPerSample);
        Assert.Equal(numSamples, (uint)meta.TotalSamples);
        Assert.Equal(TimeSpan.FromSeconds(1), meta.Duration);
    }

    [Fact]
    public async Task InspectorExtractsArtworkFromNicntArchive()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");
        if (!File.Exists(nicntPath)) return;

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = TestSamplesDir });

        var items = await service.GetCurrentItemsAsync();
        var nicntItem = items.FirstOrDefault(i => i.Name == "Brass Ensemble.nicnt");
        Assert.NotNull(nicntItem);

        var inspected = await InspectorService.InspectAsync(new[] { nicntItem }, service);

        Assert.NotNull(inspected);
        Assert.Equal("Brass Ensemble.nicnt", inspected.Title);
        Assert.True(inspected.HasImagePreview, "NICNT archive should have embedded wallpaper preview extracted");
        Assert.NotNull(inspected.PreviewImageData);
        Assert.NotEmpty(inspected.PreviewImageData);
    }

    [Fact]
    public async Task MultiSelectionAggregatesCountAndSize()
    {
        using var service = new ExplorerService();
        var items = new List<ExplorerItem>
        {
            new() { Name = "sample1.ncw", FullPath = "c:\\sample1.ncw", Kind = ItemKind.AudioFile, Size = 1000 },
            new() { Name = "sample2.ncw", FullPath = "c:\\sample2.ncw", Kind = ItemKind.AudioFile, Size = 2000 },
            new() { Name = "patch.nki", FullPath = "c:\\patch.nki", Kind = ItemKind.NkiFile, Size = 500 }
        };

        var inspected = await InspectorService.InspectAsync(items, service);

        Assert.NotNull(inspected);
        Assert.Equal("3 items selected", inspected.Title);
        Assert.Contains(inspected.Properties, p => p.Key == "Total Items" && p.Value == "3");
        Assert.Contains(inspected.Properties, p => p.Key == "Audio Samples" && p.Value == "2");
        Assert.Contains(inspected.Properties, p => p.Key == "Instruments (NKI)" && p.Value == "1");
    }

    [Theory]
    [InlineData(16, 44100, 16, 44100, true)]
    [InlineData(8, 44100, 16, 44100, true)]
    [InlineData(24, 44100, 16, 44100, false)]
    [InlineData(16, 96000, 16, 44100, false)]
    public void AudioBypassEligibilityMatchesDepthAndRate(int bits, uint rate, int targetBits, int targetRate, bool expected)
    {
        var meta = new AudioMetadata
        {
            BitsPerSample = bits,
            SampleRate = rate
        };

        Assert.Equal(expected, meta.IsBypassEligible(targetBits, targetRate));
    }
}
