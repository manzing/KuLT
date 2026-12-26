namespace KLT.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ConNCW.Core.Ncw;
using ConNCW.Core.Signatures;
using ConNCW.Core.Wav;
using KLT.App.ViewModels;
using KLT.Application.Conversion;
using KLT.Application.Tasks;
using NKXTool.Core;
using NKXTool.Core.Containers.Nkx;
using Xunit;

public class LibraryConversionTests
{
    private static readonly string SampleNkxSource =
        Environment.GetEnvironmentVariable("KULT_TEST_NKX") ?? string.Empty;

    [Fact]
    public void DummyAssetProvider_YieldsAuthenticSilentNcwPlaceholders()
    {
        byte[] monoBytes = DummyAssetProvider.GetDummyNcwBytes(1);
        Assert.NotNull(monoBytes);
        Assert.Equal(420, monoBytes.Length);

        byte[] stereoBytes = DummyAssetProvider.GetDummyNcwBytes(2);
        Assert.NotNull(stereoBytes);
        Assert.Equal(708, stereoBytes.Length);

        // Verify valid NCW format header
        var sigStore = new SignatureStore([]);
        using var msMono = new MemoryStream(monoBytes);
        var monoNcw = NcwFile.Open(msMono, sigStore, bypassSignature: true);
        Assert.Equal(1, monoNcw.Header.Channels);
        Assert.Equal(16, monoNcw.Header.Bits);

        using var msStereo = new MemoryStream(stereoBytes);
        var stereoNcw = NcwFile.Open(msStereo, sigStore, bypassSignature: true);
        Assert.Equal(2, stereoNcw.Header.Channels);
        Assert.Equal(16, stereoNcw.Header.Bits);
    }

    [Fact]
    public async Task ConvertLibraryAsync_Mode1_Simple_ConvertsLibraryAndRepacksMonolith()
    {
        if (!File.Exists(SampleNkxSource)) return;

        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_LibTest_M1_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");

        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(srcDir, "Instruments"));

        try
        {
            // Setup source library assets
            File.Copy(SampleNkxSource, Path.Combine(srcDir, "Percussion.nkx"));
            File.WriteAllText(Path.Combine(srcDir, "Instruments", "Percussion.nki"), "DUMMY_NKI_HEADER_V8");
            File.WriteAllText(Path.Combine(srcDir, "Library.nicnt"), "<nicnt><name>Percussion</name></nicnt>");
            File.WriteAllText(Path.Combine(srcDir, "wallpaper.png"), "FAKE_PNG_BYTES");

            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Simple,
                ReSamplerProfileId = 6,
                PipelineEngine = PipelineEngineType.InRam,
                EnableDummyFill = true,
                CleanWorkFiles = true
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, result.MonolithsProcessed);
            Assert.True(result.AudioSamplesConverted > 0);
            Assert.Equal(3, result.ExternalFilesCopied); // nki, nicnt, png

            // Check destination files exist
            string outNkx = Path.Combine(dstDir, "Percussion.nkx");
            Assert.True(File.Exists(outNkx));
            Assert.True(new FileInfo(outNkx).Length > 1000);

            Assert.True(File.Exists(Path.Combine(dstDir, "Instruments", "Percussion.nki")));
            Assert.True(File.Exists(Path.Combine(dstDir, "Library.nicnt")));
            Assert.True(File.Exists(Path.Combine(dstDir, "wallpaper.png")));

            // Verify repacked monolith can be opened and parsed cleanly
            using var archive = NkxArchive.Open(outNkx);
            Assert.NotEmpty(archive.Entries);
            Assert.Equal(148, archive.Entries.Count(e => !e.IsDirectory));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task ConvertLibraryAsync_Mode2_Advanced_SupportsPauseAndDummyFill()
    {
        if (!File.Exists(SampleNkxSource)) return;

        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_LibTest_M2_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");

        Directory.CreateDirectory(srcDir);
        File.Copy(SampleNkxSource, Path.Combine(srcDir, "Percussion.nkx"));

        try
        {
            bool pauseInvoked = false;
            int deletedInPause = 0;

            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Advanced,
                ReSamplerProfileId = 6,
                EnableDummyFill = true,
                PauseAfterNkx = true,
                PauseHandler = async ctx =>
                {
                    pauseInvoked = true;
                    // Delete all samples matching "Clap" (simulating user stripping sample mic/layer)
                    deletedInPause = ctx.DeleteMatchingFiles(["*Clap*"]);
                    await Task.Yield();
                    return PauseResult.Proceed();
                }
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(pauseInvoked);
            Assert.True(deletedInPause > 0);
            Assert.True(result.IsSuccess);
            Assert.Equal(deletedInPause, result.DummiesInserted);

            // Verify repacked monolith has full original entry count restored via dummies
            string outNkx = Path.Combine(dstDir, "Percussion.nkx");
            using var archive = NkxArchive.Open(outNkx);
            Assert.Equal(148, archive.Entries.Count(e => !e.IsDirectory));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task ConvertLibraryAsync_Mode4_StripMaterial_PreservesNativeBitDepth()
    {
        if (!File.Exists(SampleNkxSource)) return;

        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_LibTest_M4_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");

        Directory.CreateDirectory(srcDir);
        File.Copy(SampleNkxSource, Path.Combine(srcDir, "Percussion.nkx"));

        try
        {
            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Strip,
                EnableDummyFill = true,
                PauseAfterNkx = false
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(result.IsSuccess);
            Assert.Equal(0, result.AudioSamplesConverted); // No 24->16 dither conversion
            Assert.Equal(148, result.AudioSamplesPreserved);
            Assert.True(File.Exists(Path.Combine(dstDir, "Percussion.nkx")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void ConvertStudioViewModel_SetsDefaultsAndCalculatesPingPong()
    {
        var vm = new ConvertStudioViewModel();
        Assert.Equal(ConversionWorkflowMode.Simple, vm.WorkflowMode);
        Assert.True(vm.EnableDummyFill);
        Assert.NotNull(vm.SelectedReSamplerProfile);
        Assert.Equal(6, vm.SelectedReSamplerProfile.Id);
        Assert.NotNull(vm.SelectedPipelineEngine);

        // Ping-Pong check
        vm.SourcePath = @"C:\Libs\KontaktLib";
        vm.DestinationPath = @"D:\Libs\KontaktLib";
        Assert.True(vm.IsOptimalPingPong);

        vm.DestinationPath = @"C:\Libs\Target";
        Assert.False(vm.IsOptimalPingPong);
    }

    [Fact]
    public async Task BatchViewModel_ProcessesQueueSequentially()
    {
        if (!File.Exists(SampleNkxSource)) return;

        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_BatchTest_{Guid.NewGuid():N}");
        string lib1Src = Path.Combine(tempRoot, "Lib1");
        string lib1Dst = Path.Combine(tempRoot, "Lib1_Out");
        string lib2Src = Path.Combine(tempRoot, "Lib2");
        string lib2Dst = Path.Combine(tempRoot, "Lib2_Out");

        Directory.CreateDirectory(lib1Src);
        Directory.CreateDirectory(lib2Src);
        File.Copy(SampleNkxSource, Path.Combine(lib1Src, "Percussion.nkx"));
        File.Copy(SampleNkxSource, Path.Combine(lib2Src, "Percussion.nkx"));

        try
        {
            var vm = new BatchViewModel();
            vm.Queue.Add(new BatchLibraryItem { Name = "Lib1", SourcePath = lib1Src, DestinationPath = lib1Dst, Status = "Queued" });
            vm.Queue.Add(new BatchLibraryItem { Name = "Lib2", SourcePath = lib2Src, DestinationPath = lib2Dst, Status = "Queued" });

            vm.StartBatch();

            // Wait until both complete
            int waited = 0;
            while (vm.Queue.Any(i => i.Status != "Completed") && waited < 90000)
            {
                await Task.Delay(150);
                waited += 150;
            }

            Assert.All(vm.Queue, i => Assert.Equal("Completed", i.Status));
            Assert.True(File.Exists(Path.Combine(lib1Dst, "Percussion.nkx")));
            Assert.True(File.Exists(Path.Combine(lib2Dst, "Percussion.nkx")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task ConvertLibraryAsync_PreFiltering_BypassesAudioConversionForExcludedSamples()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_PreFilterTest_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");
        string staging = Path.Combine(tempRoot, "PackStaging");

        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(staging, "Samples"));

        byte[] ncwBytes = DummyAssetProvider.GetDummyNcwBytes(2);
        File.WriteAllBytes(Path.Combine(staging, "Samples", "Kick_Close.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(staging, "Samples", "Kick_Surround.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(staging, "Samples", "Snare_Close.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(staging, "Samples", "Snare_Surround.ncw"), ncwBytes);

        string testNkx = Path.Combine(srcDir, "Drums.nkx");
        await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = staging,
            OutputFilePath = testNkx
        });

        try
        {
            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Advanced,
                ReSamplerProfileId = 6,
                EnableDummyFill = true,
                StripPatterns = "*Surround*"
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(result.IsSuccess);
            Assert.Equal(2, result.DummiesInserted);
            Assert.Equal(2, result.AudioSamplesConverted); // Only the 2 Close samples were converted

            // Verify repacked archive contains all 4 files (2 converted + 2 dummies)
            string outNkx = Path.Combine(dstDir, "Drums.nkx");
            Assert.True(File.Exists(outNkx));
            using var archive = NkxArchive.Open(outNkx);
            Assert.Equal(4, archive.Entries.Count(e => !e.IsDirectory));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task ConvertLibraryAsync_MultiNkx_AppliesPatternToAllWithoutRePrompting()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"KLT_MultiNkxTest_{Guid.NewGuid():N}");
        string srcDir = Path.Combine(tempRoot, "SourceLib");
        string dstDir = Path.Combine(tempRoot, "DestLib");
        string staging1 = Path.Combine(tempRoot, "Staging1");
        string staging2 = Path.Combine(tempRoot, "Staging2");

        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(Path.Combine(staging1, "Samples"));
        Directory.CreateDirectory(Path.Combine(staging2, "Samples"));

        byte[] ncwBytes = DummyAssetProvider.GetDummyNcwBytes(2);
        File.WriteAllBytes(Path.Combine(staging1, "Samples", "Voice_Close.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(staging1, "Samples", "Voice_Surround.ncw"), ncwBytes);

        File.WriteAllBytes(Path.Combine(staging2, "Samples", "Flute_Close.ncw"), ncwBytes);
        File.WriteAllBytes(Path.Combine(staging2, "Samples", "Flute_Surround.ncw"), ncwBytes);

        await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = staging1,
            OutputFilePath = Path.Combine(srcDir, "Part1.nkx")
        });

        await NkxArchiveWriter.PackAsync(new NkxArchiveWriter.PackOptions
        {
            SourcePathOrFileList = staging2,
            OutputFilePath = Path.Combine(srcDir, "Part2.nkx")
        });

        try
        {
            int pauseInvocations = 0;
            var service = new LibraryConversionService();
            var options = new LibraryConversionOptions
            {
                SourceDirectory = srcDir,
                DestinationDirectory = dstDir,
                WorkflowMode = ConversionWorkflowMode.Advanced,
                ReSamplerProfileId = 6,
                EnableDummyFill = true,
                PauseAfterNkx = true,
                PauseHandler = async ctx =>
                {
                    pauseInvocations++;
                    await Task.Yield();
                    return PauseResult.Proceed(patterns: "*Surround*", applyToAll: true);
                }
            };

            var result = await service.ConvertLibraryAsync(options);

            Assert.True(result.IsSuccess);
            Assert.Equal(1, pauseInvocations); // Must be prompted only once!
            Assert.Equal(2, result.MonolithsProcessed);
            Assert.Equal(2, result.DummiesInserted); // 1 Surround sample per monolith
            Assert.Equal(2, result.AudioSamplesConverted); // 1 Close sample per monolith

            Assert.True(File.Exists(Path.Combine(dstDir, "Part1.nkx")));
            Assert.True(File.Exists(Path.Combine(dstDir, "Part2.nkx")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }
}
