using System.Buffers.Binary;
using System.IO;
using System.Text;
using KLT.Application.Extraction;
using KLT.Application.Nki;
using KLT.Application.Nki.Preview;

namespace KLT.Tests;

public sealed class NkiExtractorTests : IDisposable
{
    private readonly string _tempRoot;

    public NkiExtractorTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "KuLT_NkiExtractorTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    [Fact]
    public void Resolver_FindsLibraryRoot_FromNicntFile()
    {
        string libRoot = Path.Combine(_tempRoot, "MyLib");
        string instDir = Path.Combine(libRoot, "Instruments", "Strings");
        Directory.CreateDirectory(instDir);
        File.WriteAllBytes(Path.Combine(libRoot, "MyLib.nicnt"), [1, 2, 3]);
        string nkiPath = Path.Combine(instDir, "Violin.nki");
        File.WriteAllBytes(nkiPath, [0]);

        using var resolver = new NkiSampleResolver(nkiPath, null, new NkiKeyProvider());
        Assert.Equal(Path.GetFullPath(libRoot), Path.GetFullPath(resolver.LibraryRoot));
    }

    [Fact]
    public void Resolver_FindsLibraryRoot_FromInstrumentsAndSamplesDirs()
    {
        string libRoot = Path.Combine(_tempRoot, "NoNicntLib");
        string instDir = Path.Combine(libRoot, "Instruments");
        string samplesDir = Path.Combine(libRoot, "Samples");
        Directory.CreateDirectory(instDir);
        Directory.CreateDirectory(samplesDir);
        string nkiPath = Path.Combine(instDir, "Bass.nki");
        File.WriteAllBytes(nkiPath, [0]);

        using var resolver = new NkiSampleResolver(nkiPath, null, new NkiKeyProvider());
        Assert.Equal(Path.GetFullPath(libRoot), Path.GetFullPath(resolver.LibraryRoot));
    }

    [Fact]
    public async Task ExportAsync_PreservesTree_CopiesNkiByteForByte_AndIncludesNkrAndNicnt()
    {
        string libRoot = Path.Combine(_tempRoot, "SrcLib");
        string instDir = Path.Combine(libRoot, "Instruments", "Leads");
        string samplesDir = Path.Combine(libRoot, "Samples", "LeadA");
        Directory.CreateDirectory(instDir);
        Directory.CreateDirectory(samplesDir);

        byte[] sample1Bytes = Encoding.ASCII.GetBytes("FAKE_SAMPLE_1_DATA");
        byte[] sample2Bytes = Encoding.ASCII.GetBytes("FAKE_SAMPLE_2_DATA_LONGER");
        File.WriteAllBytes(Path.Combine(samplesDir, "lead_c3.wav"), sample1Bytes);
        File.WriteAllBytes(Path.Combine(samplesDir, "lead_c4.wav"), sample2Bytes);

        byte[] nkrBytes = Encoding.ASCII.GetBytes("FAKE_NKR_RESOURCE");
        File.WriteAllBytes(Path.Combine(libRoot, "SrcLib.nkr"), nkrBytes);

        byte[] nicntBytes = Encoding.ASCII.GetBytes("FAKE_NICNT_DATA");
        File.WriteAllBytes(Path.Combine(libRoot, "SrcLib.nicnt"), nicntBytes);

        byte[] nkiBytes = BuildSyntheticNisPreset(["Samples/LeadA/lead_c3.wav", "Samples/LeadA/lead_c4.wav"]);
        string nkiPath = Path.Combine(instDir, "Lead.nki");
        File.WriteAllBytes(nkiPath, nkiBytes);

        string destRoot = Path.Combine(_tempRoot, "Exported");
        var service = new NkiExtractorService();
        var result = await service.ExportAsync([nkiPath], new NkiExportOptions
        {
            DestinationFolder = destRoot,
            CreateLibrarySubfolder = false,
            PreserveDirectoryTree = true,
            IncludeNkrFiles = true,
            IncludeNicntFiles = true
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.InstrumentsCopied);
        Assert.Equal(2, result.SamplesCopied);
        Assert.Equal(1, result.NkrFilesCopied);
        Assert.Equal(1, result.NicntFilesCopied);
        Assert.Empty(result.MissingSamples);
        Assert.Empty(result.Warnings);

        string exportedNki = Path.Combine(destRoot, "Instruments", "Leads", "Lead.nki");
        Assert.True(File.Exists(exportedNki));
        Assert.Equal(nkiBytes, File.ReadAllBytes(exportedNki));

        Assert.True(File.Exists(Path.Combine(destRoot, "SrcLib.nkr")));
        Assert.Equal(nkrBytes, File.ReadAllBytes(Path.Combine(destRoot, "SrcLib.nkr")));

        Assert.True(File.Exists(Path.Combine(destRoot, "SrcLib.nicnt")));
        Assert.Equal(nicntBytes, File.ReadAllBytes(Path.Combine(destRoot, "SrcLib.nicnt")));

        Assert.True(File.Exists(Path.Combine(destRoot, "Samples", "LeadA", "lead_c3.wav")));
        Assert.True(File.Exists(Path.Combine(destRoot, "Samples", "LeadA", "lead_c4.wav")));
    }

    [Fact]
    public async Task ExportAsync_DeduplicatesSharedSamplesAndCompanions_AcrossMultipleNkis()
    {
        string libRoot = Path.Combine(_tempRoot, "SharedLib");
        string instDir = Path.Combine(libRoot, "Instruments");
        string samplesDir = Path.Combine(libRoot, "Samples");
        Directory.CreateDirectory(instDir);
        Directory.CreateDirectory(samplesDir);

        File.WriteAllBytes(Path.Combine(samplesDir, "shared.ncw"), [1, 2, 3, 4]);
        File.WriteAllBytes(Path.Combine(samplesDir, "only_a.ncw"), [5, 6, 7]);
        File.WriteAllBytes(Path.Combine(libRoot, "SharedLib.nkr"), [9, 9]);
        File.WriteAllBytes(Path.Combine(libRoot, "SharedLib.nicnt"), [8, 8]);

        string nkiA = Path.Combine(instDir, "A.nki");
        string nkiB = Path.Combine(instDir, "B.nki");
        File.WriteAllBytes(nkiA, BuildSyntheticNisPreset(["Samples/shared.ncw", "Samples/only_a.ncw"]));
        File.WriteAllBytes(nkiB, BuildSyntheticNisPreset(["Samples/shared.ncw", "Samples/missing_b.ncw"]));

        string destRoot = Path.Combine(_tempRoot, "ExportMulti");
        var service = new NkiExtractorService();
        var result = await service.ExportAsync([nkiA, nkiB], new NkiExportOptions
        {
            DestinationFolder = destRoot,
            PreserveDirectoryTree = true,
            IncludeNkrFiles = true,
            IncludeNicntFiles = true,
            CollisionPolicy = CollisionPolicy.Overwrite
        });

        Assert.Equal(2, result.InstrumentsCopied);
        Assert.Equal(2, result.SamplesCopied);
        Assert.Equal(1, result.SamplesSkippedDuplicate);
        Assert.Equal(1, result.NkrFilesCopied);
        Assert.Equal(1, result.NicntFilesCopied);
        Assert.Single(result.MissingSamples);
        Assert.Equal("Samples/missing_b.ncw", result.MissingSamples[0]);
    }

    [Fact]
    public async Task ExportAsync_EmitsWarnings_WhenPackingNkxOrCompressingNcw()
    {
        string libRoot = Path.Combine(_tempRoot, "WarnLib");
        string instDir = Path.Combine(libRoot, "Instruments");
        Directory.CreateDirectory(instDir);
        string nkiPath = Path.Combine(instDir, "Patch.nki");
        File.WriteAllBytes(nkiPath, BuildSyntheticNisPreset([]));

        string destRoot = Path.Combine(_tempRoot, "ExportWarn");
        var service = new NkiExtractorService();
        var result = await service.ExportAsync([nkiPath], new NkiExportOptions
        {
            DestinationFolder = destRoot,
            PackSamplesIntoDedicatedNkx = true,
            CompressWavToNcw = true
        });

        Assert.Equal(2, result.Warnings.Count);
        Assert.Contains(result.Warnings, w => w.Contains(".nkx", StringComparison.OrdinalIgnoreCase) && w.Contains("resave", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.Contains("ncw", StringComparison.OrdinalIgnoreCase) && w.Contains("resave", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Analyzer_ReportsCountsAndExactDiskFootprint()
    {
        string libRoot = Path.Combine(_tempRoot, "AnalyzeLib");
        string instDir = Path.Combine(libRoot, "Instruments");
        string samplesDir = Path.Combine(libRoot, "Samples");
        Directory.CreateDirectory(instDir);
        Directory.CreateDirectory(samplesDir);

        byte[] s1 = new byte[1024];
        byte[] s2 = new byte[2048];
        File.WriteAllBytes(Path.Combine(samplesDir, "one.wav"), s1);
        File.WriteAllBytes(Path.Combine(samplesDir, "two.wav"), s2);
        File.WriteAllBytes(Path.Combine(libRoot, "AnalyzeLib.nkr"), [1]);
        File.WriteAllBytes(Path.Combine(libRoot, "AnalyzeLib.nicnt"), [2]);

        byte[] nkiBytes = BuildSyntheticNisPreset(["Samples/one.wav", "Samples/two.wav", "Samples/missing.wav"]);
        string nkiPath = Path.Combine(instDir, "AnalyzerTest.nki");
        File.WriteAllBytes(nkiPath, nkiBytes);

        var report = NkiAnalyzerService.Analyze(nkiPath);

        Assert.True(report.IsSuccess);
        Assert.False(report.IsMonolith);
        Assert.Equal(3, report.ReferencedSampleCount);
        Assert.Equal(2, report.ResolvedSampleCount);
        Assert.Equal(1, report.MissingSampleCount);
        Assert.Equal(nkiBytes.LongLength, report.InstrumentSizeBytes);
        Assert.Equal(3072, report.SamplesSizeBytes);
        Assert.Equal(nkiBytes.LongLength + 3072, report.TotalSizeBytes);
        Assert.Equal(1, report.NkrCount);
        Assert.Equal(1, report.NicntCount);
    }

    /// <summary>
    /// Builds a minimal unencrypted NISound ("hsin") container holding a single FilenameTableLegacy (0x3D) chunk.
    /// </summary>
    private static byte[] BuildSyntheticNisPreset(IReadOnlyList<string> samplePaths)
    {
        // Build chunk 0x3D (legacy filename list): u32 count + BFileName entries
        using var fnMs = new MemoryStream();
        using var fnBw = new BinaryWriter(fnMs, Encoding.Unicode, leaveOpen: true);
        fnBw.Write((uint)samplePaths.Count);
        foreach (var path in samplePaths)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            fnBw.Write(parts.Length);
            foreach (var part in parts)
            {
                fnBw.Write((byte)1); // segment kind with UTF-16LE length-prefixed string
                fnBw.Write(part.Length);
                fnBw.Write(Encoding.Unicode.GetBytes(part));
            }
        }
        byte[] fnData = fnMs.ToArray();

        // Wrap chunk header (u16 id, u32 len)
        byte[] chunkStream = new byte[6 + fnData.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(chunkStream.AsSpan(0, 2), 0x3D);
        BinaryPrimitives.WriteUInt32LittleEndian(chunkStream.AsSpan(2, 4), (uint)fnData.Length);
        fnData.CopyTo(chunkStream, 6);

        // Build PresetChunkItem (0x6D): [u32 ver1=1][u32 checksum=0][u32 ver2=1][u64 size][chunkStream]
        byte[] presetPayload = new byte[20 + chunkStream.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(presetPayload.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(presetPayload.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(presetPayload.AsSpan(12, 8), (ulong)chunkStream.Length);
        chunkStream.CopyTo(presetPayload, 20);

        // Inner base ItemData (NISD, 0x01)
        byte[] innerLayer = BuildItemDataLayer("NISD", 0x01, []);
        // Outer PresetChunkItem ItemData (NISD, 0x6D) wrapping innerLayer
        byte[] outerBody = new byte[innerLayer.Length + presetPayload.Length];
        innerLayer.CopyTo(outerBody, 0);
        presetPayload.CopyTo(outerBody, innerLayer.Length);
        byte[] outerLayer = BuildItemDataLayer("NISD", 0x6D, outerBody);

        // NIS item container header (40 bytes) + outerLayer
        byte[] container = new byte[40 + outerLayer.Length];
        BinaryPrimitives.WriteUInt64LittleEndian(container.AsSpan(0, 8), (ulong)container.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(8, 4), 1);
        container[12] = (byte)'h';
        container[13] = (byte)'s';
        container[14] = (byte)'i';
        container[15] = (byte)'n';
        outerLayer.CopyTo(container, 40);

        return container;
    }

    private static byte[] BuildItemDataLayer(string domainId, uint itemId, byte[] body)
    {
        byte[] layer = new byte[20 + body.Length];
        BinaryPrimitives.WriteUInt64LittleEndian(layer.AsSpan(0, 8), (ulong)layer.Length);
        // Domain id is stored reversed in ItemData header
        byte[] dom = Encoding.ASCII.GetBytes(domainId);
        Array.Reverse(dom);
        dom.CopyTo(layer, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(layer.AsSpan(12, 4), itemId);
        BinaryPrimitives.WriteUInt32LittleEndian(layer.AsSpan(16, 4), 1);
        body.CopyTo(layer, 20);
        return layer;
    }
}
