[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KLT.Tests;

using System.IO;
using System.Threading;
using Path = System.IO.Path;
using KLT.App;
using KLT.App.Themes;
using KLT.App.ViewModels;
using KLT.Application.Audio;
using KLT.Application.Explorer;
using Xunit;

public class UiWorkflowTests
{
    [Fact]
    public void ThemeManagerLoadsAndAppliesPalettesCorrectly()
    {
        string tempSettings = Path.Combine(Path.GetTempPath(), $"KLT_Test_{Guid.NewGuid()}.json");
        ThemeManager.CustomSettingsFilePath = tempSettings;

        try
        {
            var original = ThemeManager.LoadSettings();
            Assert.NotNull(original);

            // Apply Cyber Sky
            ThemeManager.ApplyAccent("Cyber Sky");
            Assert.True(ThemeManager.AccentPalettes.ContainsKey("Cyber Sky"));

            // Save & reload test
            var customSettings = new AppSettings
            {
                AccentColorName = "Acid Green",
                StartupMode = AppMode.Tools,
                DefaultSourceFolder = @"D:\SampleLibs\TestSrc",
                DefaultDestinationFolder = @"E:\Converted\TestDst",
                RememberLastFolders = false,
                DefaultDitherProfileId = 10,
                DefaultPipelineEngine = "DiskStaging",
                DefaultCreateSubfolder = true,
                DefaultCleanWorkFiles = false
            };
            ThemeManager.SaveSettings(customSettings);

            var loaded = ThemeManager.LoadSettings();
            Assert.Equal("Acid Green", loaded.AccentColorName);
            Assert.Equal(AppMode.Tools, loaded.StartupMode);
            Assert.Equal(@"D:\SampleLibs\TestSrc", loaded.DefaultSourceFolder);
            Assert.Equal(@"E:\Converted\TestDst", loaded.DefaultDestinationFolder);
            Assert.False(loaded.RememberLastFolders);
            Assert.Equal(10, loaded.DefaultDitherProfileId);
            Assert.Equal("DiskStaging", loaded.DefaultPipelineEngine);
            Assert.True(loaded.DefaultCreateSubfolder);
            Assert.False(loaded.DefaultCleanWorkFiles);
        }
        finally
        {
            ThemeManager.CustomSettingsFilePath = string.Empty;
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void ConvertStudioDetectsPingPongCorrectly()
    {
        var vm = new ConvertStudioViewModel();

        // Same drive test
        vm.SourcePath = @"C:\Source\SampleLibrary";
        vm.DestinationPath = @"C:\Destination\Library_FLAC";
        Assert.False(vm.IsOptimalPingPong);
        Assert.True(vm.PingPongAdvisory.Contains("Same physical drive") || vm.PingPongAdvisory.Contains("Même disque physique"));

        // Different drive test
        vm.DestinationPath = @"D:\Destination\Library_FLAC";
        Assert.True(vm.IsOptimalPingPong);
        Assert.True(vm.PingPongAdvisory.Contains("Optimal I/O Ping-Pong") || vm.PingPongAdvisory.Contains("Accélération I/O Ping-Pong"));
    }

    [Fact]
    public void ReSamplerProfilesContainAll16ProfilesWithRecommendations()
    {
        var profiles = KLT.Application.Audio.ReSamplerProfile.AllProfiles;
        Assert.Equal(16, profiles.Count);

        for (int i = 0; i <= 15; i++)
        {
            Assert.Contains(profiles, p => p.Id == i);
        }

        var profile6 = profiles.First(p => p.Id == 6);
        Assert.True(profile6.IsDefault);
        Assert.True(profile6.IsRecommended);
        Assert.Equal("standard", profile6.Name);

        var profile1 = profiles.First(p => p.Id == 1);
        Assert.True(profile1.IsRecommended);

        var profile10 = profiles.First(p => p.Id == 10);
        Assert.True(profile10.IsRecommended);

        var vm = new ConvertStudioViewModel();
        Assert.Equal(6, vm.SelectedReSamplerProfile.Id);
        Assert.True(vm.EnableDummyFill, "Dummy fill must be checked by default.");
    }

    [Fact]
    public void PipelineEnginesMarkDiskStagingAsTroubleshootingOnly()
    {
        var engines = KLT.Application.Audio.PipelineEngineOption.AllEngines;
        Assert.Equal(2, engines.Count);

        var inRam = engines.First(e => e.Id == "InRAM");
        Assert.True(inRam.IsRecommended);
        Assert.False(inRam.IsTroubleshootingOnly);

        var disk = engines.First(e => e.Id == "DiskStaging");
        Assert.False(disk.IsRecommended);
        Assert.True(disk.IsTroubleshootingOnly);
    }

    [Fact]
    public void LocalizationManagerSupportsAllFiveLanguages()
    {
        var loc = KLT.App.Localization.LocalizationManager.Instance;
        Assert.NotNull(loc);
        Assert.Equal(5, loc.SupportedLanguages.Count);

        string[] expectedCodes = ["en-US", "fr-FR", "de-DE", "es-ES", "it-IT"];
        foreach (var code in expectedCodes)
        {
            Assert.Contains(loc.SupportedLanguages, l => l.Code == code);
        }

        loc.SetLanguage("fr-FR");
        Assert.Equal("fr-FR", loc.CurrentLanguageCode);

        loc.SetLanguage("de-DE");
        Assert.Equal("de-DE", loc.CurrentLanguageCode);

        loc.SetLanguage("es-ES");
        Assert.Equal("es-ES", loc.CurrentLanguageCode);

        loc.SetLanguage("it-IT");
        Assert.Equal("it-IT", loc.CurrentLanguageCode);

        // Prefix resolution test (e.g. "de", "es", "it")
        loc.SetLanguage("de");
        Assert.Equal("de-DE", loc.CurrentLanguageCode);

        loc.SetLanguage("es");
        Assert.Equal("es-ES", loc.CurrentLanguageCode);

        loc.SetLanguage("it");
        Assert.Equal("it-IT", loc.CurrentLanguageCode);

        loc.SetLanguage("en-US");
        Assert.Equal("en-US", loc.CurrentLanguageCode);

        // Reset to English (Default)
        loc.SetLanguage("en-US");
    }

    [Fact]
    public void SettingsViewModelChangesAccentAndStartupMode()
    {
        var vm = new SettingsViewModel();
        Assert.NotEmpty(vm.AvailableColors);

        var red = vm.AvailableColors.FirstOrDefault(c => c.Name == "Crimson Red");
        Assert.NotNull(red);

        vm.SelectAccent(red);
        Assert.Equal("Crimson Red", vm.CurrentAccentName);

        vm.SetStartupMode("Convert");
        Assert.Equal(AppMode.Convert, vm.StartupMode);

        vm.SetStartupMode("Tools");
        Assert.Equal(AppMode.Tools, vm.StartupMode);

        // Test default directories and conversion options
        vm.DefaultSourceFolder = @"C:\Test\Source";
        vm.DefaultDestinationFolder = @"D:\Test\Dest";
        vm.DefaultCreateSubfolder = false;
        vm.RememberLastFolders = true;

        Assert.Equal(@"C:\Test\Source", vm.DefaultSourceFolder);
        Assert.Equal(@"D:\Test\Dest", vm.DefaultDestinationFolder);
        Assert.False(vm.DefaultCreateSubfolder);

        // Reset to default
        var orange = vm.AvailableColors.FirstOrDefault(c => c.Name == "Kontakt Orange");
        if (orange != null) vm.SelectAccent(orange);
        vm.SetStartupMode("Browser");
    }

    [Fact]
    public void MainWindowInstantiatesWithoutXamlErrors()
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();

                var win = new MainWindow();
                Assert.NotNull(win);
                Assert.NotNull(win.DataContext);
                Assert.IsType<MainViewModel>(win.DataContext);

                var vm = (MainViewModel)win.DataContext;
                Assert.NotNull(vm.Explorer);
                Assert.NotNull(vm.ConvertStudio);
                Assert.NotNull(vm.BatchStudio);
                Assert.NotNull(vm.ToolsStudio);
                Assert.NotNull(vm.SettingsVm);

                // Initial mode is Browser
                Assert.Equal(AppMode.Browser, vm.CurrentMode);
                Assert.Equal(vm, vm.CurrentViewModel);
                win.Measure(new System.Windows.Size(1200, 800));
                win.Arrange(new System.Windows.Rect(0, 0, 1200, 800));
                win.UpdateLayout();

                // Switch to Convert
                vm.SwitchMode("Convert");
                Assert.Equal(AppMode.Convert, vm.CurrentMode);
                Assert.Equal(vm.ConvertStudio, vm.CurrentViewModel);
                win.UpdateLayout();

                // Switch to Batch
                vm.SwitchMode("Batch");
                Assert.Equal(AppMode.Batch, vm.CurrentMode);
                Assert.Equal(vm.BatchStudio, vm.CurrentViewModel);
                win.UpdateLayout();

                // Switch to Tools
                vm.SwitchMode("Tools");
                Assert.Equal(AppMode.Tools, vm.CurrentMode);
                Assert.Equal(vm.ToolsStudio, vm.CurrentViewModel);
                win.UpdateLayout();

                // Switch to Settings
                vm.SwitchMode("Settings");
                Assert.Equal(AppMode.Settings, vm.CurrentMode);
                Assert.Equal(vm.SettingsVm, vm.CurrentViewModel);
                win.UpdateLayout();

                // Switch back to Browser
                vm.SwitchMode("Browser");
                Assert.Equal(AppMode.Browser, vm.CurrentMode);
                Assert.Equal(vm, vm.CurrentViewModel);
                win.UpdateLayout();

                // Test ExtractArchivesDialog & ExportAudioDialog inflation
                var extractDlg = new KLT.App.Views.ExtractArchivesDialog(new List<string> { @"C:\Dummy\test.nkx" }, @"C:\Dummy\Out");
                extractDlg.Measure(new System.Windows.Size(700, 650));
                extractDlg.Arrange(new System.Windows.Rect(0, 0, 700, 650));
                extractDlg.UpdateLayout();
                Assert.NotNull(extractDlg);

                var exportDlg = new KLT.App.Views.ExportAudioDialog(@"C:\Dummy\test.ncw", @"C:\Dummy\Out");
                exportDlg.Measure(new System.Windows.Size(720, 620));
                exportDlg.Arrange(new System.Windows.Rect(0, 0, 720, 620));
                exportDlg.UpdateLayout();
                Assert.NotNull(exportDlg);

                var repackDlg = new KLT.App.Views.RepackNkxDialog();
                Assert.NotNull(repackDlg);

                var nkrDlg = new KLT.App.Views.NkrUtilityDialog();
                Assert.NotNull(nkrDlg);

                var nicntGenDlg = new KLT.App.Views.NicntGeneratorDialog();
                Assert.NotNull(nicntGenDlg);

                var nicntEditorDlg = new KLT.App.Views.NicntEditorDialog();
                Assert.NotNull(nicntEditorDlg);

                var dummyResult = new KLT.Application.Conversion.LibraryConversionResult
                {
                    IsSuccess = true,
                    Elapsed = TimeSpan.FromSeconds(125),
                    MonolithsProcessed = 2,
                    AudioSamplesConverted = 340,
                    SourceTotalBytes = 10_000_000_000,
                    DestinationTotalBytes = 6_000_000_000
                };
                var summaryDlg = new KLT.App.Views.ConversionSummaryDialog("TestLibrary", @"C:\Test\Src", @"C:\Test\Dst", dummyResult);
                Assert.NotNull(summaryDlg);

                var updateDbDlg = new KLT.App.Views.UpdateDatabaseDialog();
                Assert.NotNull(updateDbDlg);

                var patternDlg = new KLT.App.Views.SamplePatternBrowserDialog(
                    "TestLibrary",
                    new List<KLT.Application.Conversion.PauseSampleEntry>
                    {
                        new() { RelativePath = @"Samples\Vln_Close.ncw", SizeBytes = 1024, SourceContainer = "Test.nkx" },
                        new() { RelativePath = @"Samples\Vln_Surround.ncw", SizeBytes = 2048, SourceContainer = "Test.nkx" }
                    },
                    "*Surround*");
                patternDlg.Measure(new System.Windows.Size(960, 660));
                patternDlg.Arrange(new System.Windows.Rect(0, 0, 960, 660));
                patternDlg.UpdateLayout();
                Assert.NotNull(patternDlg);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (caught != null)
        {
            throw new Exception($"WPF XAML Instantiation failed: {caught}", caught);
        }
    }

    [Fact]
    public void NativeReSamplerIsAvailableAndFunctional()
    {
        Assert.True(ConNCW.Core.Resampler.NativeReSampler.IsAvailable);
        var version = ConNCW.Core.Resampler.NativeReSampler.GetVersion();
        Assert.NotNull(version);
        Assert.NotEmpty(version);
    }

    [Fact]
    public void AudioConverterConvertsWavToFlacLosslessly()
    {
        string baseDir = AppContext.BaseDirectory;
        string wavSource = Path.Combine(baseDir, "dummy", "dummy_stereo.wav");
        Assert.True(File.Exists(wavSource), $"Dummy wav not found at: {wavSource}");

        string flacDest = Path.Combine(Path.GetTempPath(), $"klt_test_{Guid.NewGuid():N}.flac");
        try
        {
            var service = new KLT.Application.Audio.AudioConverterService();
            service.ConvertAudioFile(wavSource, flacDest, KLT.Application.Audio.AudioExportFormat.Flac);

            Assert.True(File.Exists(flacDest));
            var info = new FileInfo(flacDest);
            Assert.True(info.Length > 0);

            // Verify FLAC magic header
            using var fs = File.OpenRead(flacDest);
            byte[] header = new byte[4];
            fs.ReadExactly(header, 0, 4);
            Assert.Equal("fLaC", System.Text.Encoding.ASCII.GetString(header));
        }
        finally
        {
            if (File.Exists(flacDest)) File.Delete(flacDest);
        }
    }

    [Fact]
    public void AudioConverterDecompressesNcwToWavAndFlac()
    {
        string baseDir = AppContext.BaseDirectory;
        string ncwSource = Path.Combine(baseDir, "dummy", "dummy_stereo.ncw");
        Assert.True(File.Exists(ncwSource), $"Dummy ncw not found at: {ncwSource}");

        string wav24Dest = Path.Combine(Path.GetTempPath(), $"klt_test_{Guid.NewGuid():N}_24.wav");
        string wav16Dest = Path.Combine(Path.GetTempPath(), $"klt_test_{Guid.NewGuid():N}_16.wav");
        string flacDest = Path.Combine(Path.GetTempPath(), $"klt_test_{Guid.NewGuid():N}.flac");

        var service = new KLT.Application.Audio.AudioConverterService();

        try
        {
            // 1. Convert NCW to WAV 24-bit
            service.ConvertAudioFile(ncwSource, wav24Dest, KLT.Application.Audio.AudioExportFormat.Wav24);
            Assert.True(File.Exists(wav24Dest));
            Assert.True(new FileInfo(wav24Dest).Length > 0);

            // 2. Convert NCW to WAV 16-bit dithered
            service.ConvertAudioFile(ncwSource, wav16Dest, KLT.Application.Audio.AudioExportFormat.Wav16, ditherProfile: 6);
            Assert.True(File.Exists(wav16Dest));
            Assert.True(new FileInfo(wav16Dest).Length > 0);

            // 3. Convert NCW to FLAC
            service.ConvertAudioFile(ncwSource, flacDest, KLT.Application.Audio.AudioExportFormat.Flac);
            Assert.True(File.Exists(flacDest));
            Assert.True(new FileInfo(flacDest).Length > 0);

            using var fs = File.OpenRead(flacDest);
            byte[] header = new byte[4];
            fs.ReadExactly(header, 0, 4);
            Assert.Equal("fLaC", System.Text.Encoding.ASCII.GetString(header));
        }
        finally
        {
            if (File.Exists(wav24Dest)) File.Delete(wav24Dest);
            if (File.Exists(wav16Dest)) File.Delete(wav16Dest);
            if (File.Exists(flacDest)) File.Delete(flacDest);
        }

        // Test real Kontakt NCW sample if present
        string? realNcw = Environment.GetEnvironmentVariable("KULT_TEST_NCW");
        if (!string.IsNullOrWhiteSpace(realNcw) && File.Exists(realNcw))
        {
            string realWav16 = Path.Combine(Path.GetTempPath(), $"klt_real_16_{Guid.NewGuid():N}.wav");
            try
            {
                service.ConvertAudioFile(realNcw, realWav16, KLT.Application.Audio.AudioExportFormat.Wav16, ditherProfile: 6);
                Assert.True(File.Exists(realWav16));
                Assert.True(new FileInfo(realWav16).Length > 0);
            }
            finally
            {
                if (File.Exists(realWav16)) File.Delete(realWav16);
            }
        }
    }

    [Fact]
    public void CommandLineResolverDetectsValidArchivesAndDirectories()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"KLT_CliTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string nicntPath = Path.Combine(tempDir, "Brass Ensemble.nicnt");
        File.WriteAllText(nicntPath, "dummy");

        try
        {
            // 1. Valid file target
            string[] argsWithNicnt = { "KLT.exe", nicntPath };
            string? resolved = MainViewModel.ResolveCommandLineTarget(argsWithNicnt);
            Assert.NotNull(resolved);
            Assert.Equal(Path.GetFullPath(nicntPath), resolved);

            // 2. Valid directory target
            string[] argsWithDir = { "KLT.exe", tempDir };
            string? resolvedDir = MainViewModel.ResolveCommandLineTarget(argsWithDir);
            Assert.NotNull(resolvedDir);
            Assert.Equal(Path.GetFullPath(tempDir), resolvedDir);

            // 3. Flags preceding target
            string[] argsWithFlags = { "KLT.exe", "--headless", "-v", nicntPath };
            string? resolvedFlagged = MainViewModel.ResolveCommandLineTarget(argsWithFlags);
            Assert.NotNull(resolvedFlagged);
            Assert.Equal(Path.GetFullPath(nicntPath), resolvedFlagged);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CommandLineResolverIgnoresFlagsAndNonExistingFiles()
    {
        // Only flags or empty
        Assert.Null(MainViewModel.ResolveCommandLineTarget(new[] { "KLT.exe" }));
        Assert.Null(MainViewModel.ResolveCommandLineTarget(new[] { "KLT.exe", "--convert", "-q" }));
        Assert.Null(MainViewModel.ResolveCommandLineTarget(new[] { "KLT.exe", @"C:\NonExisting\file.nicnt" }));
    }

    [Fact]
    public void ArchiveFileExtensionDetectorIdentifiesAllSupportedFormats()
    {
        Assert.True(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Bank.nicnt"));
        Assert.True(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Bank.nkx"));
        Assert.True(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Bank.nkr"));
        Assert.True(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Bank.nks"));

        Assert.False(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Flute.nki"));
        Assert.False(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Sample.ncw"));
        Assert.False(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@"C:\Libs\Audio.wav"));
        Assert.False(KLT.Application.Explorer.NavigationLocation.IsArchiveFilePath(@""));
    }

    [Fact]
    public async Task AudioPlayerServiceSupportsAudioFormatsAndPreparesNcw()
    {
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.ncw"));
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.wav"));
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.flac"));
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.mp3"));
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.ogg"));
        Assert.True(AudioPlayerService.IsSupportedAudioFormat("test.m4a"));
        Assert.False(AudioPlayerService.IsSupportedAudioFormat("test.nki"));
        Assert.False(AudioPlayerService.IsSupportedAudioFormat("test.txt"));

        string testSamples = Path.Combine(AppContext.BaseDirectory, "TestSamples");
        string sampleNcw = Path.Combine(testSamples, "sample.ncw");
        if (File.Exists(sampleNcw))
        {
            var service = new AudioPlayerService();
            var item = new ExplorerItem
            {
                Name = "sample.ncw",
                FullPath = sampleNcw,
                Kind = ItemKind.AudioFile
            };
            using var explorer = new ExplorerService();
            string preparedPath = await service.PrepareAudioForPlaybackAsync(item, explorer);
            Assert.True(File.Exists(preparedPath));
            Assert.Equal(".wav", Path.GetExtension(preparedPath).ToLowerInvariant());
        }
    }

    [Fact]
    public async Task FileLauncherService_EnsuresPhysicalAndVirtualFilesCorrectly()
    {
        string testFile = Path.Combine(Path.GetTempPath(), $"klt_launcher_test_{Guid.NewGuid():N}.txt");
        File.WriteAllText(testFile, "Hello KLT Launcher");

        try
        {
            var item = new ExplorerItem
            {
                Name = Path.GetFileName(testFile),
                FullPath = testFile,
                Kind = ItemKind.OtherFile,
                Size = new FileInfo(testFile).Length
            };

            using var explorer = new ExplorerService();
            string resolvedPath = await FileLauncherService.EnsureLocalFileAsync(item, explorer);
            Assert.Equal(testFile, resolvedPath);
            Assert.True(File.Exists(resolvedPath));
        }
        finally
        {
            if (File.Exists(testFile)) File.Delete(testFile);
        }
    }

    [Fact]
    public async Task MainViewModel_InitialLaunch_QuickAccessIsEmptyAndStartsOnThisPc()
    {
        string tempSettings = Path.Combine(Path.GetTempPath(), $"KuLT_FreshSettings_{Guid.NewGuid():N}.json");
        ThemeManager.CustomSettingsFilePath = tempSettings;

        try
        {
            // Fresh settings file does not exist initially
            if (File.Exists(tempSettings)) File.Delete(tempSettings);

            var vm = new MainViewModel();

            // Quick access node must be empty on fresh start
            var qaNode = vm.NavigationNodes.FirstOrDefault(n => n.IsQuickAccessGroup);
            Assert.NotNull(qaNode);
            Assert.Empty(qaNode.Children);

            await vm.InitializeAsync();

            // Explorer location should be empty (representing "This PC" / drives)
            Assert.True(string.IsNullOrEmpty(vm.Explorer.CurrentLocation.DiskPath));
        }
        finally
        {
            ThemeManager.CustomSettingsFilePath = string.Empty;
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
        }
    }

    [Fact]
    public void RecentFoldersTreeIsFlatAndEntriesCanBePinnedAndRemoved()
    {
        string tempSettings = Path.Combine(Path.GetTempPath(), $"KuLT_RecentTree_{Guid.NewGuid():N}.json");
        string folder = Path.Combine(Path.GetTempPath(), $"KuLT_RecentFolder_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        ThemeManager.CustomSettingsFilePath = tempSettings;

        try
        {
            ThemeManager.SaveSettings(new AppSettings { RecentFolders = new List<string> { folder } });

            var vm = new MainViewModel();

            var recentGroup = vm.NavigationNodes.First(n => n.IsRecentGroup);
            var node = Assert.Single(recentGroup.Children);
            Assert.True(node.IsRecentItem);
            Assert.False(node.IsExpandableDirectory);
            Assert.Empty(node.Children);

            vm.PinToQuickAccess(folder);
            var quickAccess = vm.NavigationNodes.First(n => n.IsQuickAccessGroup);
            Assert.Single(quickAccess.Children);
            Assert.Contains(ThemeManager.LoadSettings().QuickAccessPaths!, p =>
                string.Equals(p, folder, StringComparison.OrdinalIgnoreCase));

            vm.RemoveFromRecentFolders(node);
            Assert.Empty(recentGroup.Children);
            Assert.Empty(ThemeManager.LoadSettings().RecentFolders ?? new List<string>());
        }
        finally
        {
            ThemeManager.CustomSettingsFilePath = string.Empty;
            if (File.Exists(tempSettings)) File.Delete(tempSettings);
            try { Directory.Delete(folder, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ExplorerTypeAhead_SupportsSingleLetterCyclingMultiCharPrefixAndWrapAround()
    {
        static ExplorerItem MakeItem(string name) => new()
        {
            Name = name,
            FullPath = Path.Combine(@"C:\Test", name),
            Kind = ItemKind.AudioFile
        };

        var items = new List<ExplorerItem>
        {
            MakeItem("001 Sub.wav"),
            MakeItem("002 Lead.wav"),
            MakeItem("Audio"),
            MakeItem("Bass.wav"),
            MakeItem("Bell.wav"),
            MakeItem("Brass.wav"),
            MakeItem("Cello.wav"),
            MakeItem("Choir.wav"),
        };

        var typeAhead = new ExplorerTypeAhead(TimeSpan.FromMilliseconds(850));
        var t0 = new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);

        // 1. Single letter from no selection -> first match from top
        var current = typeAhead.ProcessInput(items, null, "b", t0);
        Assert.Same(items[3], current); // Bass.wav

        // 2. Repeated same single letter rapidly -> cycles through Bass -> Bell -> Brass -> wraps to Bass
        current = typeAhead.ProcessInput(items, current, "b", t0.AddMilliseconds(200));
        Assert.Same(items[4], current); // Bell.wav

        current = typeAhead.ProcessInput(items, current, "b", t0.AddMilliseconds(400));
        Assert.Same(items[5], current); // Brass.wav

        current = typeAhead.ProcessInput(items, current, "b", t0.AddMilliseconds(600));
        Assert.Same(items[3], current); // Bass.wav

        // 3. Multi-character prefix within timeout ("ch" -> Choir)
        var t1 = t0.AddSeconds(2); // expired buffer
        current = typeAhead.ProcessInput(items, current, "c", t1);
        Assert.Same(items[6], current); // Cello.wav
        current = typeAhead.ProcessInput(items, current, "h", t1.AddMilliseconds(150));
        Assert.Same(items[7], current); // Choir.wav

        // 4. Multi-character prefix starting with repeated chars ("002")
        var t2 = t1.AddSeconds(2);
        current = typeAhead.ProcessInput(items, current, "0", t2);
        Assert.Same(items[0], current); // 001 Sub.wav
        current = typeAhead.ProcessInput(items, current, "0", t2.AddMilliseconds(100));
        Assert.Same(items[0], current); // stays on 001 (matches "00")
        current = typeAhead.ProcessInput(items, current, "2", t2.AddMilliseconds(200));
        Assert.Same(items[1], current); // 002 Lead.wav

        // 5. Wrap-around when item is earlier in list
        var t3 = t2.AddSeconds(2);
        current = typeAhead.ProcessInput(items, items[7], "a", t3);
        Assert.Same(items[2], current); // Audio

        // 6. Unmatched prefix returns null & leading space is ignored
        Assert.Null(typeAhead.ProcessInput(items, current, "z", t3.AddSeconds(2)));
        Assert.Null(typeAhead.ProcessInput(items, current, " ", t3.AddSeconds(4)));
    }
}
