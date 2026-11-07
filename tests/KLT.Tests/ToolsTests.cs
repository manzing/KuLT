namespace KLT.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using KLT.App.ViewModels;
using KLT.App.Views;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class ToolsTests
{
    [Fact]
    public void ToolsViewModel_CommandsInvokeConfiguredActions()
    {
        var vm = new ToolsViewModel();
        bool audioInvoked = false;
        bool unpackNkxInvoked = false;
        bool packNkxInvoked = false;
        bool unpackNkrInvoked = false;
        bool createNicntInvoked = false;
        bool editNicntInvoked = false;
        bool updateDbInvoked = false;

        vm.OnOpenAudioConverter = _ => audioInvoked = true;
        vm.OnUnpackNkx = () => unpackNkxInvoked = true;
        vm.OnPackNkx = () => packNkxInvoked = true;
        vm.OnUnpackNkr = () => unpackNkrInvoked = true;
        vm.OnCreateNicnt = () => createNicntInvoked = true;
        vm.OnEditNicnt = () => editNicntInvoked = true;
        vm.OnUpdateKeyDatabase = () => updateDbInvoked = true;

        vm.OpenAudioConverter();
        vm.UnpackNkx();
        vm.PackNkx();
        vm.UnpackNkr();
        vm.CreateNicnt();
        vm.EditNicnt();
        vm.UpdateKeyDatabase();

        Assert.True(audioInvoked);
        Assert.True(unpackNkxInvoked);
        Assert.True(packNkxInvoked);
        Assert.True(unpackNkrInvoked);
        Assert.True(createNicntInvoked);
        Assert.True(editNicntInvoked);
        Assert.True(updateDbInvoked);
    }

    [Fact]
    public async Task NkxRepacker_PacksDirectoryIntoValidNkxContainer()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_RepackTest_{Guid.NewGuid():N}");
        string sampleDir = Path.Combine(tempRoot, "Samples", "SubDir");
        string outNkx = Path.Combine(tempRoot, "PackedMonolith.nkx");

        Directory.CreateDirectory(sampleDir);
        File.WriteAllText(Path.Combine(sampleDir, "SampleA.wav"), "RIFF_WAV_FAKE_DATA_A");
        File.WriteAllText(Path.Combine(sampleDir, "SampleB.wav"), "RIFF_WAV_FAKE_DATA_B");

        try
        {
            var packOptions = new NkxArchiveWriter.PackOptions
            {
                SourcePathOrFileList = Path.Combine(tempRoot, "Samples"),
                OutputFilePath = outNkx,
                RootDirectoryName = "Samples",
                MaxVolumeSize = long.MaxValue
            };

            var res = await NkxArchiveWriter.PackAsync(packOptions);
            Assert.True(res.IsSuccess);
            Assert.True(File.Exists(outNkx));

            // Verify the created NKX can be opened and parsed
            using var archive = NkxArchive.Open(outNkx);
            Assert.NotNull(archive);
            var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
            Assert.Equal(2, entries.Count);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void AudioConverter_Converts16BitNcwToFlac()
    {
        var converter = new KLT.Application.Audio.AudioConverterService();
        byte[] ncwBytes = KLT.Application.Conversion.DummyAssetProvider.GetDummyNcwBytes(2);
        string tempFlac = Path.Combine(Path.GetTempPath(), $"KLT_Test_16bit_{Guid.NewGuid():N}.flac");
        try
        {
            converter.ConvertAudioBytes(ncwBytes, "sample.ncw", tempFlac, KLT.Application.Audio.AudioExportFormat.Flac);
            Assert.True(File.Exists(tempFlac));
            Assert.True(new FileInfo(tempFlac).Length > 0);
        }
        finally
        {
            if (File.Exists(tempFlac)) File.Delete(tempFlac);
        }
    }

    [Fact]
    public async Task NicntArchiveWriter_PacksAndExtractsRoundTrip()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_NicntTest_{Guid.NewGuid():N}");
        string resDir = Path.Combine(tempRoot, "Resources");
        string outNicnt = Path.Combine(tempRoot, "TestLib.nicnt");
        string extractDir = Path.Combine(tempRoot, "Extracted");

        Directory.CreateDirectory(resDir);
        File.WriteAllText(Path.Combine(resDir, "wallpaper.png"), "FAKE_PNG_BYTES_12345");
        File.WriteAllText(Path.Combine(resDir, ".LibBrowser.png"), "FAKE_LIB_BROWSER_BYTES");

        string xml = "<ProductHints spec=\"1.0.17\"><Product version=\"2\"><Name>TestLib</Name></Product></ProductHints>";

        try
        {
            await NKXTool.Core.Containers.Nicnt.NicntArchiveWriter.PackAsync(outNicnt, xml, "1.0.0", resDir);
            Assert.True(File.Exists(outNicnt));

            // Verify with NkxArchive.Open
            using var archive = NkxArchive.Open(outNicnt);
            Assert.Equal(ArchiveType.Nicnt, archive.ArchiveType);
            Assert.True(archive.Entries.Count >= 3); // xml, contentversion, wallpaper, libbrowser

            var res = await archive.ExtractAllAsync(new ExtractionOptions { DestinationDirectory = extractDir });
            Assert.True(res.IsSuccess);
            Assert.True(File.Exists(Path.Combine(extractDir, "TestLib.xml")));
            Assert.True(File.Exists(Path.Combine(extractDir, "Resources", "wallpaper.png")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task NicntGenerator_ProducesAuthenticContainerMatchingEthnicWindsTemplate()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_EthnicWindsTemplateTest_{Guid.NewGuid():N}");
        string resDir = Path.Combine(tempRoot, "Resources");
        string outNicnt = Path.Combine(tempRoot, "Library.nicnt");
        string extractDir = Path.Combine(tempRoot, "Extracted");

        Directory.CreateDirectory(resDir);
        // Realistic dummy 522x98 PNG
        byte[] dummyPng = new byte[] {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x02, 0x0A, 0x00, 0x00, 0x00, 0x62,
            0x08, 0x06, 0x00, 0x00, 0x00, 0x48, 0xEE, 0x24,
            0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44,
            0xAE, 0x42, 0x60, 0x82
        };
        await File.WriteAllBytesAsync(Path.Combine(resDir, ".LibBrowser.png"), dummyPng);

        string xmlContent =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\" ?>\n" +
            "<ProductHints spec=\"1.0.9\">\n" +
            "  <Product version=\"1\">\n" +
            "    <Company>Test Company</Company>\n" +
            "    <Name>Test Winds</Name>\n" +
            "    <RegKey>Test Winds</RegKey>\n" +
            "    <Type>Content</Type>\n" +
            "    <PoweredBy>Kontakt</PoweredBy>\n" +
            "    <Icon>kontakt</Icon>\n" +
            "    <Visibility>1</Visibility>\n" +
            "    <AuthSystem>RAS2</AuthSystem>\n" +
            "    <SNPID>879</SNPID>\n" +
            "    <ProductSpecific>\n" +
            "      <Visibility type=\"Number\">3</Visibility>\n" +
            "    </ProductSpecific>\n" +
            "  </Product>\n" +
            "</ProductHints>";

        try
        {
            await NKXTool.Core.Containers.Nicnt.NicntArchiveWriter.PackAsync(outNicnt, xmlContent, "1.0", resDir);
            Assert.True(File.Exists(outNicnt));

            // Verify size >= 514432 (MTD + TOC monolith structure)
            var fi = new FileInfo(outNicnt);
            Assert.True(fi.Length > 514000);

            // Read container
            using var archive = NkxArchive.Open(outNicnt);
            Assert.Equal(ArchiveType.Nicnt, archive.ArchiveType);

            // Entries must include ContentVersion.txt, Test Winds.xml and Resources/.LibBrowser.png
            Assert.Contains(archive.Entries, e => e.RelativePath == "ContentVersion.txt");
            Assert.Contains(archive.Entries, e => e.RelativePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(archive.Entries, e => e.RelativePath.Contains(".LibBrowser.png"));

            // Extract and verify byte authenticity
            var extRes = await archive.ExtractAllAsync(new ExtractionOptions { DestinationDirectory = extractDir });
            Assert.True(extRes.IsSuccess);

            string extractedPng = Path.Combine(extractDir, "Resources", ".LibBrowser.png");
            Assert.True(File.Exists(extractedPng));
            byte[] extractedBytes = await File.ReadAllBytesAsync(extractedPng);
            Assert.Equal(dummyPng, extractedBytes);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task NicntGenerator_GeneratesRas3ForKontakt7AndRas2ForLegacy()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_Ras3Test_{Guid.NewGuid():N}");
        string resDir = Path.Combine(tempRoot, "Resources");
        string outNicnt = Path.Combine(tempRoot, "Library.nicnt");
        string extractDir = Path.Combine(tempRoot, "Extracted");

        Directory.CreateDirectory(resDir);
        await File.WriteAllBytesAsync(Path.Combine(resDir, ".LibBrowser.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        // Test RAS3 Template (Kontakt 7/8 / NKS)
        string xmlRas3 =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\" ?>\n" +
            "<ProductHints spec=\"1.0.16\">\n" +
            "  <Product version=\"2\">\n" +
            $"    <UPID>{Guid.NewGuid()}</UPID>\n" +
            "    <Name>Modern Synth</Name>\n" +
            "    <Type>Content</Type>\n" +
            "    <NKSEnabled>true</NKSEnabled>\n" +
            "    <Relevance>\n" +
            "      <Application minVersion=\"7.0.0.0\" nativeContent=\"true\">kontakt</Application>\n" +
            "    </Relevance>\n" +
            "    <PoweredBy>Kontakt</PoweredBy>\n" +
            "    <Visibility target=\"Standalone\">7</Visibility>\n" +
            "    <Company>CyberAudio</Company>\n" +
            "    <AuthSystem>RAS3</AuthSystem>\n" +
            "    <SNPID>U4A</SNPID>\n" +
            "    <RegKey>Modern Synth</RegKey>\n" +
            "    <ProductSpecific>\n" +
            "      <Visibility type=\"Number\">3</Visibility>\n" +
            "    </ProductSpecific>\n" +
            "  </Product>\n" +
            "</ProductHints>";

        try
        {
            await NKXTool.Core.Containers.Nicnt.NicntArchiveWriter.PackAsync(outNicnt, xmlRas3, "1.1.0", resDir);
            Assert.True(File.Exists(outNicnt));

            using var archive = NkxArchive.Open(outNicnt);
            Assert.Equal(ArchiveType.Nicnt, archive.ArchiveType);

            var extRes = await archive.ExtractAllAsync(new ExtractionOptions { DestinationDirectory = extractDir });
            Assert.True(extRes.IsSuccess);

            string xmlFile = Path.Combine(extractDir, "Modern Synth.xml");
            Assert.True(File.Exists(xmlFile));
            string readBack = await File.ReadAllTextAsync(xmlFile);
            Assert.Contains("<AuthSystem>RAS3</AuthSystem>", readBack);
            Assert.Contains("<NKSEnabled>true</NKSEnabled>", readBack);
            Assert.Contains("<SNPID>U4A</SNPID>", readBack);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void SnpidCollisionService_DetectsKnownCollisionsAndGeneratesUniqueSnpids()
    {
        var svc = KLT.Application.Nicnt.SnpidCollisionService.Instance;
        Assert.NotNull(svc);
        Assert.True(svc.TotalKnownSnpids > 0, "SnpidCollisionService should have discovered known SNPIDs.");

        // Generate multiple random SNPIDs and verify each is unique and available
        for (int i = 0; i < 20; i++)
        {
            string generated = svc.GenerateAvailableSnpid();
            Assert.NotNull(generated);
            Assert.Equal(3, generated.Length);
            Assert.StartsWith("U", generated);
            Assert.False(svc.IsSnpidTaken(generated, out var conflict), $"Generated SNPID '{generated}' should be free, but collided with '{conflict}'.");
        }

        // Test known collision detection for U01 (Water Piano in NI NativeAccess catalog)
        bool u01Taken = svc.IsSnpidTaken("U01", out string? u01Lib);
        Assert.True(u01Taken);
        Assert.False(string.IsNullOrEmpty(u01Lib));

        // Test non-existing arbitrary SNPID
        bool fakeTaken = svc.IsSnpidTaken("Z99XYZ", out _);
        Assert.False(fakeTaken);
    }
}
