namespace KLT.App.ViewModels;

using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.App.Localization;
using KLT.App.Themes;
using KLT.App.Views;
using KLT.Application.Audio;
using KLT.Application.Explorer;
using KLT.Application.Extraction;
using KLT.Application.Nki;
using KLT.Application.Tasks;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;
using NKXTool.Core.Cryptography;

public partial class MainViewModel : ObservableObject
{
    public string AppTitle => "KLT — Kontakt Library Toolkit";

    public ExplorerViewModel Explorer { get; }
    public InspectorViewModel Inspector { get; }
    public AudioPlayerViewModel AudioPlayer { get; }

    public ConvertStudioViewModel ConvertStudio { get; }
    public BatchViewModel BatchStudio { get; }
    public ToolsViewModel ToolsStudio { get; }
    public SettingsViewModel SettingsVm { get; }
    public TaskQueueViewModel TaskQueueVm { get; }

    [ObservableProperty]
    private AppMode _currentMode = AppMode.Browser;

    [ObservableProperty]
    private object _currentViewModel = null!;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private NavigationNode? _selectedNavNode;

    private NavigationNode _quickAccessNode = null!;
    private NavigationNode _recentNode = null!;
    private NavigationNode _thisPcNode = null!;

    public ObservableCollection<NavigationNode> NavigationNodes { get; } = new();

    public MainViewModel()
    {
        var explorerService = new ExplorerService();
        AudioPlayer = new AudioPlayerViewModel();
        Inspector = new InspectorViewModel(explorerService, AudioPlayer);
        Explorer = new ExplorerViewModel(explorerService, Inspector, AudioPlayer);
        Explorer.RecentFoldersChanged += OnRecentFoldersChanged;

        ConvertStudio = new ConvertStudioViewModel();
        ConvertStudio.ConversionSourceUsed += path => Explorer.MarkFolderUsed(path);
        BatchStudio = new BatchViewModel();
        ToolsStudio = new ToolsViewModel();
        ToolsStudio.OnOpenAudioConverter = (src) => ExportAudio(src);
        ToolsStudio.OnUnpackNkx = () => ExecuteExtractArchives(openEmpty: true);
        ToolsStudio.OnPackNkx = () => PackNkx();
        ToolsStudio.OnUnpackNkr = () => OpenNkrUtility();
        ToolsStudio.OnCreateNicnt = () => GenerateNicnt();
        ToolsStudio.OnEditNicnt = () => EditNicnt();
        ToolsStudio.OnExtractInstrument = () => ExtractInstrument();
        ToolsStudio.OnUpdateKeyDatabase = () => UpdateKeyDatabase();
        SettingsVm = new SettingsViewModel();
        TaskQueueVm = new TaskQueueViewModel();

        var settings = ThemeManager.LoadSettings();
        ThemeManager.ApplyAccent(settings.AccentColorName);
        KLT.App.Localization.LocalizationManager.Instance.SetLanguage(settings.Language);
        ConvertStudio.ApplySettings(settings);
        SettingsVm.OnSettingsUpdated = (updated) =>
        {
            ConvertStudio.ApplySettings(updated);
        };
        SettingsVm.OnSettingsImported = () =>
        {
            // Quick Access and Recent folders come from the settings file: rebuild them.
            InitializeNavigationTree();
        };
        CurrentMode = settings.StartupMode;
        CurrentViewModel = ResolveViewModel(CurrentMode);

        InitializeNavigationTree();

        // The three group titles come from the resource dictionaries. Retitle them in place when
        // the language changes: rebuilding the tree would drop what the user had expanded, and
        // would probe the disk again for the recent folders.
        LocalizationManager.Instance.PropertyChanged += (_, _) => UpdateNavigationTitles();
    }

    private object ResolveViewModel(AppMode mode) => mode switch
    {
        AppMode.Browser => this,
        AppMode.Convert => ConvertStudio,
        AppMode.Batch => BatchStudio,
        AppMode.Tools => ToolsStudio,
        AppMode.Settings => SettingsVm,
        _ => this
    };

    partial void OnCurrentModeChanged(AppMode value)
    {
        CurrentViewModel = ResolveViewModel(value);
    }

    public async Task InitializeAsync()
    {
        string? cliTarget = GetCommandLineTarget();

        if (!string.IsNullOrEmpty(cliTarget))
        {
            CurrentMode = AppMode.Browser;
            StatusText = $"Opening {Path.GetFileName(cliTarget)}...";
            await Explorer.OpenTargetAsync(cliTarget);
            StatusText = $"Opened {Path.GetFileName(cliTarget)}";
            return;
        }

        var settings = ThemeManager.LoadSettings();
        string startPath = string.Empty;

        // If a default source folder is configured and valid, use it
        if (!string.IsNullOrWhiteSpace(settings.DefaultSourceFolder) && Directory.Exists(settings.DefaultSourceFolder))
        {
            startPath = settings.DefaultSourceFolder;
        }
        else if (settings.RememberLastFolders && !string.IsNullOrWhiteSpace(settings.LastBrowserFolder) && (Directory.Exists(settings.LastBrowserFolder) || File.Exists(settings.LastBrowserFolder)))
        {
            startPath = settings.LastBrowserFolder;
        }

        // Clean default: navigates to "This PC" (drives list) when startPath is empty
        await Explorer.InitializeAsync(startPath);
    }

    private static string? GetCommandLineTarget()
    {
        return ResolveCommandLineTarget(Environment.GetCommandLineArgs());
    }

    public static string? ResolveCommandLineTarget(string[] args)
    {
        try
        {
            if (args.Length <= 1) return null;

            foreach (var arg in args.Skip(1))
            {
                if (string.IsNullOrWhiteSpace(arg)) continue;
                if (arg.StartsWith('-') || arg.StartsWith('/')) continue;

                string cleaned = arg.Trim('"', '\'');
                if (File.Exists(cleaned) || Directory.Exists(cleaned))
                {
                    return Path.GetFullPath(cleaned);
                }
            }
        }
        catch
        {
            // Ignore CLI parsing errors
        }

        return null;
    }

    partial void OnSelectedNavNodeChanged(NavigationNode? value)
    {
        if (value != null && !string.IsNullOrEmpty(value.Location.DiskPath))
        {
            Explorer.Navigate(value.Location);
        }
    }

    [RelayCommand]
    public void SetMode(AppMode mode)
    {
        CurrentMode = mode;
        StatusText = $"Switched to {mode} mode";
    }

    [RelayCommand]
    public void SwitchMode(string? modeName)
    {
        if (Enum.TryParse<AppMode>(modeName, ignoreCase: true, out var mode))
        {
            SetMode(mode);
        }
    }

    [RelayCommand]
    public void OpenConvertStudio()
    {
        string? targetPath = Explorer.SelectedItem?.FullPath;
        if (string.IsNullOrEmpty(targetPath) || !Directory.Exists(targetPath))
        {
            targetPath = Explorer.CurrentLocation.DiskPath;
        }

        if (!string.IsNullOrEmpty(targetPath) && Directory.Exists(targetPath))
        {
            ConvertStudio.SetSourceFromBrowser(targetPath);
        }

        CurrentMode = AppMode.Convert;
        StatusText = "Switched to Convert Studio";
    }

    [RelayCommand]
    public void OpenSettings()
    {
        CurrentMode = AppMode.Settings;
        StatusText = "Settings opened";
    }

    [RelayCommand]
    public void ToggleInspector()
    {
        Inspector.IsVisible = !Inspector.IsVisible;
    }

    [RelayCommand]
    public void ConvertLibrary()
    {
        OpenConvertStudio();
    }

    [RelayCommand]
    public void ExtractArchives()
    {
        ExecuteExtractArchives(openEmpty: false);
    }

    public void ExecuteExtractArchives(bool openEmpty = false)
    {
        // 1. Determine extraction targets and suggestions
        var candidateArchives = new List<string>();
        string? suggestedDest = null;
        string? folderToScan = null;
        HashSet<string>? selectedInternalEntries = null;

        if (!openEmpty)
        {
            bool isInsideArchive = NavigationLocation.IsArchiveFilePath(Explorer.CurrentLocation.DiskPath);

            if (isInsideArchive)
            {
                // Inside virtual archive
                candidateArchives.Add(Explorer.CurrentLocation.DiskPath);
                suggestedDest = Path.GetDirectoryName(Explorer.CurrentLocation.DiskPath);

                var selItems = Explorer.SelectedItems.Where(i => !i.IsDirectory).ToList();
                if (selItems.Count > 0)
                {
                    selectedInternalEntries = selItems
                        .Select(i => (i.ArchiveEntry?.RelativePath ?? i.VirtualPath).Replace('\\', '/'))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                }
            }
            else
            {
                var selArchives = Explorer.SelectedItems
                    .Where(i => ExtractionService.IsArchiveFile(i.FullPath))
                    .Select(i => i.FullPath)
                    .ToList();

                if (selArchives.Count == 0 && Explorer.SelectedItem != null && ExtractionService.IsArchiveFile(Explorer.SelectedItem.FullPath))
                {
                    selArchives.Add(Explorer.SelectedItem.FullPath);
                }

                if (selArchives.Count > 0)
                {
                    candidateArchives = selArchives;
                    suggestedDest = Path.GetDirectoryName(candidateArchives[0]);
                }
                else if (Explorer.SelectedItem?.IsDirectory == true)
                {
                    folderToScan = Explorer.SelectedItem.FullPath;
                    suggestedDest = folderToScan;
                }
                else if (!string.IsNullOrEmpty(Explorer.CurrentLocation.DiskPath) && Directory.Exists(Explorer.CurrentLocation.DiskPath))
                {
                    folderToScan = Explorer.CurrentLocation.DiskPath;
                    suggestedDest = folderToScan;
                }
            }
        }

        // 2. Open Extraction Dialog
        ExtractArchivesDialog dialog = !string.IsNullOrEmpty(folderToScan)
            ? new ExtractArchivesDialog(folderToScan, suggestedDest)
            : new ExtractArchivesDialog(candidateArchives, suggestedDest);

        dialog.Owner = System.Windows.Application.Current?.MainWindow;
        if (dialog.ShowDialog() != true)
            return;

        var archives = dialog.FinalArchiveList;
        var options = dialog.Options;
        if (selectedInternalEntries != null)
        {
            options.SelectedInternalEntries = selectedInternalEntries;
        }

        if (archives.Count == 0) return;

        // 3. Create and enqueue sequential UserTask
        string title = archives.Count == 1
            ? $"Extract {Path.GetFileName(archives[0])}"
            : $"Extract {archives.Count} archives";

        string srcDesc = archives.Count == 1
            ? Path.GetFileName(archives[0])
            : $"{archives.Count} archives ({Path.GetFileName(options.DestinationFolder)})";

        var task = new UserTask(
            title,
            "Extraction",
            srcDesc,
            options.DestinationFolder,
            async (prog, ct) =>
            {
                var service = new ExtractionService();
                for (int i = 0; i < archives.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var arch = archives[i];
                    await service.ExtractArchiveAsync(arch, options, prog, ct);
                }
            });

        TaskQueue.Default.Enqueue(task);
        Explorer.MarkFolderUsed(folderToScan ?? (archives.Count > 0 ? Path.GetDirectoryName(archives[0]) : null));
        StatusText = $"Enqueued extraction task: {title}";
    }

    [RelayCommand]
    public void ExportAudio(string? requestedSource = null)
    {
        List<string> initialSources = [];
        if (!string.IsNullOrEmpty(requestedSource))
        {
            initialSources.Add(requestedSource);
        }
        else
        {
            initialSources = Explorer.SelectedItems
                .Where(x => !string.IsNullOrEmpty(x.FullPath))
                .Select(x => x.FullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (initialSources.Count == 0 && !string.IsNullOrEmpty(Explorer.CurrentLocation.DiskPath))
            {
                initialSources.Add(Explorer.CurrentLocation.DiskPath);
            }
        }

        var dialog = new ExportAudioDialog(initialSources)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        if (dialog.ShowDialog() != true) return;

        var sources = dialog.SourcePaths;
        if (sources.Count == 0) return;

        string dest = dialog.DestinationDirectory;
        var format = dialog.TargetFormat;
        int dither = dialog.DitherProfile;
        bool recursive = dialog.Recursive;
        bool overwrite = dialog.Overwrite;

        string formatLabel = format switch
        {
            AudioExportFormat.Wav24 => "WAV 24-bit",
            AudioExportFormat.Wav16 => "WAV 16-bit",
            AudioExportFormat.Flac => "FLAC Lossless",
            AudioExportFormat.Ncw => "NCW Monolith",
            _ => format.ToString()
        };

        string firstSource = sources[0];
        string title = sources.Count == 1
            ? (File.Exists(firstSource)
                ? $"Convert {Path.GetFileName(firstSource)} -> {formatLabel}"
                : $"Convert audio in {Path.GetFileName(firstSource)} -> {formatLabel}")
            : (sources.All(File.Exists)
                ? $"Convert {sources.Count} audio files -> {formatLabel}"
                : $"Convert {sources.Count} items -> {formatLabel}");

        string sourceLabel = sources.Count == 1
            ? Path.GetFileName(firstSource)
            : $"{sources.Count} items";

        var task = new UserTask(
            title,
            "Audio Conversion",
            sourceLabel,
            dest,
            async (prog, ct) =>
            {
                var service = new AudioConverterService();
                var archiveFiles = new List<string>();
                var audioFiles = new List<string>();
                var directories = new List<string>();

                foreach (string src in sources)
                {
                    if (File.Exists(src) && NavigationLocation.IsArchiveFilePath(src))
                    {
                        archiveFiles.Add(src);
                    }
                    else if (File.Exists(src))
                    {
                        audioFiles.Add(src);
                    }
                    else if (Directory.Exists(src))
                    {
                        directories.Add(src);
                    }
                }

                if (audioFiles.Count > 0)
                {
                    await service.ConvertFilesAsync(audioFiles, dest, format, dither, overwrite, prog, ct);
                }

                foreach (string archive in archiveFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    // A container is not an audio file: export its samples, converted, instead of
                    // copying the whole archive under a .wav/.flac name.
                    var extractionService = new ExtractionService();
                    var audioEntries = extractionService.GetAudioEntryPaths(archive);
                    if (audioEntries.Count == 0)
                    {
                        string message = $"'{Path.GetFileName(archive)}' contains no audio sample to export.";
                        prog.Report(new TaskProgress { Message = message });

                        if (archiveFiles.Count == 1 && audioFiles.Count == 0 && directories.Count == 0)
                        {
                            throw new InvalidOperationException(
                                $"{message} Pick an audio file, or an archive that holds samples.");
                        }
                        continue;
                    }

                    await extractionService.ExtractArchiveAsync(archive, new ArchiveExtractionOptions
                    {
                        DestinationFolder = dest,
                        ExtractEachArchiveToOwnFolder = true,
                        AudioFormat = format,
                        DitherProfile = dither,
                        CollisionPolicy = overwrite ? CollisionPolicy.Overwrite : CollisionPolicy.Skip,
                        SelectedInternalEntries = new HashSet<string>(audioEntries, StringComparer.OrdinalIgnoreCase)
                    }, prog, ct);
                }

                foreach (string dir in directories)
                {
                    ct.ThrowIfCancellationRequested();
                    await service.ConvertDirectoryAsync(dir, dest, format, dither, recursive, overwrite, prog, ct);
                }
            });

        TaskQueue.Default.Enqueue(task);
        Explorer.MarkFolderUsed(Directory.Exists(firstSource) ? firstSource : Path.GetDirectoryName(firstSource));
        StatusText = $"Enqueued audio conversion: {title}";
    }

    [RelayCommand]
    public void ExportFileList()
    {
        string? targetArchive = null;
        if (NavigationLocation.IsArchiveFilePath(Explorer.CurrentLocation.DiskPath))
        {
            targetArchive = Explorer.CurrentLocation.DiskPath;
        }
        else
        {
            var selArchive = Explorer.SelectedItems
                .FirstOrDefault(i => ExtractionService.IsArchiveFile(i.FullPath));
            if (selArchive != null)
            {
                targetArchive = selArchive.FullPath;
            }
        }

        if (string.IsNullOrEmpty(targetArchive) || !File.Exists(targetArchive))
        {
            StatusText = "Please select a supported archive (.nkx, .nkr, .nicnt) to export its file list.";
            return;
        }

        string archiveName = Path.GetFileNameWithoutExtension(targetArchive);
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"Export File List — {Path.GetFileName(targetArchive)}",
            Filter = "Text file (*.txt)|*.txt|CSV file (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = $"{archiveName}_filelist.txt",
            InitialDirectory = Path.GetDirectoryName(targetArchive)
        };

        if (sfd.ShowDialog() != true) return;

        string destFile = sfd.FileName;
        bool isCsv = destFile.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);

        var task = new UserTask(
            $"Export list for {Path.GetFileName(targetArchive)}",
            "ListExport",
            Path.GetFileName(targetArchive),
            Path.GetFileName(destFile),
            async (prog, ct) =>
            {
                var service = new FileListExportService();
                await service.ExportFileListAsync(targetArchive, destFile, isCsv, prog, ct);
            });

        TaskQueue.Default.Enqueue(task);
        Explorer.MarkFolderUsed(Path.GetDirectoryName(targetArchive));
        StatusText = $"Enqueued file list export: {Path.GetFileName(destFile)}";
    }

    [RelayCommand]
    public void PackNkx(string? sourceFolder = null)
    {
        string? initial = sourceFolder;
        if (string.IsNullOrEmpty(initial))
        {
            var sel = Explorer.SelectedItems.FirstOrDefault();
            if (sel != null && Directory.Exists(sel.FullPath))
            {
                initial = sel.FullPath;
            }
        }

        var dialog = new RepackNkxDialog(initial)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        if (dialog.ShowDialog() != true) return;

        string src = dialog.SourceFolder;
        string dst = dialog.DestinationFile;
        string root = dialog.RootDirName;
        long maxVol = dialog.MaxVolumeSize;

        var task = new UserTask(
            $"Pack NKX: {Path.GetFileName(dst)}",
            "NkxPack",
            src,
            dst,
            async (prog, ct) =>
            {
                var packOptions = new NkxArchiveWriter.PackOptions
                {
                    SourcePathOrFileList = src,
                    OutputFilePath = dst,
                    RootDirectoryName = root,
                    MaxVolumeSize = maxVol
                };

                var packProgress = new Progress<ExtractionProgress>(ep =>
                {
                    prog.Report(new TaskProgress
                    {
                        ItemsProcessed = ep.ProcessedFiles,
                        TotalItems = ep.TotalFiles,
                        CurrentItemName = Path.GetFileName(ep.CurrentFile ?? string.Empty),
                        Message = $"Packing '{Path.GetFileName(dst)}' ({ep.ProcessedFiles}/{ep.TotalFiles})..."
                    });
                });

                var res = await NkxArchiveWriter.PackAsync(packOptions, packProgress, ct);
                if (!res.IsSuccess)
                {
                    throw new InvalidOperationException($"Pack failed. {res.FailedFiles.Count} errors.");
                }
            });

        TaskQueue.Default.Enqueue(task);
        Explorer.MarkFolderUsed(src);
        StatusText = $"Enqueued NKX pack task: {Path.GetFileName(dst)}";
    }

    [RelayCommand]
    public void GenerateNicnt(string? targetDir = null)
    {
        string? initial = targetDir;
        if (string.IsNullOrEmpty(initial))
        {
            var sel = Explorer.SelectedItems.FirstOrDefault();
            if (sel != null && Directory.Exists(sel.FullPath))
            {
                initial = sel.FullPath;
            }
            else if (!string.IsNullOrEmpty(Explorer.CurrentLocation.DiskPath) && Directory.Exists(Explorer.CurrentLocation.DiskPath))
            {
                initial = Explorer.CurrentLocation.DiskPath;
            }
        }

        var dialog = new NicntGeneratorDialog(initial)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        dialog.ShowDialog();
    }

    [RelayCommand]
    public void OpenNkrUtility(string? initialNkrPath = null)
    {
        string? initial = initialNkrPath;
        if (string.IsNullOrEmpty(initial))
        {
            var sel = Explorer.SelectedItems.FirstOrDefault(x => x.FullPath.EndsWith(".nkr", StringComparison.OrdinalIgnoreCase));
            if (sel != null && File.Exists(sel.FullPath))
            {
                initial = sel.FullPath;
            }
        }

        var dialog = new NkrUtilityDialog(initial)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        dialog.ShowDialog();
    }

    [RelayCommand]
    public void EditNicnt(string? initialNicntPath = null)
    {
        string? initial = initialNicntPath;
        if (string.IsNullOrEmpty(initial))
        {
            var sel = Explorer.SelectedItems.FirstOrDefault(x => x.FullPath.EndsWith(".nicnt", StringComparison.OrdinalIgnoreCase) || x.FullPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            if (sel != null && File.Exists(sel.FullPath))
            {
                initial = sel.FullPath;
            }
        }

        var dialog = new NicntEditorDialog(initial)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        dialog.ShowDialog();
    }

    [RelayCommand]
    public void ExtractInstrument()
    {
        var initialNkis = Explorer.SelectedItems
            .Where(x => !x.IsDirectory && !string.IsNullOrEmpty(x.FullPath) &&
                        (x.FullPath.EndsWith(".nki", StringComparison.OrdinalIgnoreCase) ||
                         x.FullPath.EndsWith(".nkm", StringComparison.OrdinalIgnoreCase)))
            .Select(x => x.FullPath)
            .ToList();

        var dialog = new NkiExtractorDialog(initialNkis)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        if (dialog.ShowDialog() != true)
            return;

        var instruments = dialog.SelectedInstruments.ToList();
        var options = dialog.Options;
        if (instruments.Count == 0)
            return;

        string title = instruments.Count == 1
            ? $"Extract instrument {Path.GetFileName(instruments[0])}"
            : $"Extract {instruments.Count} instruments";

        string srcDesc = instruments.Count == 1
            ? Path.GetFileName(instruments[0])
            : $"{instruments.Count} instruments";

        var task = new UserTask(
            title,
            "NKI Extraction",
            srcDesc,
            options.DestinationFolder,
            async (prog, ct) =>
            {
                var service = new NkiExtractorService();
                var res = await service.ExportAsync(instruments, options, prog, ct);

                string summary = $"Instruments: {res.InstrumentsCopied}\n" +
                                 $"Samples: {res.SamplesCopied}" +
                                 (res.SamplesSkippedDuplicate > 0 ? $" ({res.SamplesSkippedDuplicate} duplicate(s) skipped)" : "") + "\n" +
                                 $"Companion files: {res.NkrFilesCopied} .nkr, {res.NicntFilesCopied} .nicnt\n" +
                                 $"Missing samples: {res.MissingSamples.Count}\n" +
                                 $"Total written: {NkiAnalysisReport.FormatBytes(res.TotalBytesWritten)}";

                if (res.RebuiltNkxCount > 0)
                    summary += $"\nOriginal NKX rebuilt: {res.RebuiltNkxCount}";
                if (res.DedicatedNkxCreated > 0)
                    summary += $"\nDedicated NKX created: {res.DedicatedNkxCreated}";
                if (res.WavConvertedToNcw > 0)
                    summary += $"\nWAV compressed to NCW: {res.WavConvertedToNcw}";
                if (res.Warnings.Count > 0)
                    summary += "\n\nWarnings:\n- " + string.Join("\n- ", res.Warnings);
                if (res.Errors.Count > 0)
                    summary += "\n\nErrors:\n- " + string.Join("\n- ", res.Errors.Take(10));

                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    MessageBox.Show(
                        summary,
                        "NKI Instrument Extractor",
                        MessageBoxButton.OK,
                        res.Errors.Count > 0 ? MessageBoxImage.Error :
                        res.HasWarnings ? MessageBoxImage.Warning : MessageBoxImage.Information);
                });
            });

        TaskQueue.Default.Enqueue(task);
        StatusText = $"Enqueued NKI extraction task: {title}";
    }

    [RelayCommand]
    public void UpdateKeyDatabase()
    {
        var dialog = new Views.UpdateDatabaseDialog
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        if (dialog.ShowDialog() != true)
            return;

        string baseDir = AppContext.BaseDirectory;
        string targetDb = Path.Combine(baseDir, NkxKeyDatabase.DefaultDbFileName);

        UserTask task;

        switch (dialog.SelectedSource)
        {
            case Views.KeyDatabaseUpdateSource.Online:
                task = new UserTask(
                    "Update Key Database (Online phints)",
                    "DatabaseUpdate",
                    NkxKeyDatabase.OnlineSourceUrl,
                    targetDb,
                    async (prog, ct) =>
                    {
                        try
                        {
                            prog.Report(new TaskProgress { Message = "Downloading and parsing online product hints from Native Instruments..." });
                            var result = await NkxKeyDatabase.UpdateFromOnlinePhintsAsync(targetDb, ct);
                            prog.Report(new TaskProgress
                            {
                                Percentage = 100,
                                Message = $"Updated nklibs.db from online phints: {result.TotalEntries} total entries ({result.EntriesAdded} added, {result.EntriesUpdated} updated, {result.ProductsScanned} products scanned)."
                            });

                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"La base de clés nklibs.db a été mise à jour avec succès depuis les serveurs officiels Native Instruments.\n\n• Entrées totales : {result.TotalEntries}\n• Ajoutées : {result.EntriesAdded}\n• Mises à jour : {result.EntriesUpdated}\n• Produits scannés : {result.ProductsScanned}",
                                    "Mise à jour nklibs.db réussie",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            });
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            string errDetails = ex.InnerException != null ? $"{ex.Message} ({ex.InnerException.Message})" : ex.Message;
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"Échec de la mise à jour en ligne de la base nklibs.db :\n\n{errDetails}\n\nVérifiez votre connexion Internet ou vos paramètres de pare-feu.",
                                    "Erreur de connexion Internet",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Error);
                            });
                            throw;
                        }
                    });
                break;

            case Views.KeyDatabaseUpdateSource.LocalNativeAccess:
                string localXml = dialog.SelectedXmlPath ?? NkxKeyDatabase.ResolveDefaultNativeAccessXmlPath();
                task = new UserTask(
                    "Update Key Database (Local NativeAccess.xml)",
                    "DatabaseUpdate",
                    localXml,
                    targetDb,
                    async (prog, ct) =>
                    {
                        try
                        {
                            prog.Report(new TaskProgress { Message = "Parsing local NativeAccess.xml and updating nklibs.db..." });
                            var result = await Task.Run(() => NkxKeyDatabase.UpdateFromNativeAccessXml(localXml, targetDb), ct);
                            prog.Report(new TaskProgress
                            {
                                Percentage = 100,
                                Message = $"Updated nklibs.db from NativeAccess.xml: {result.TotalEntries} total entries ({result.EntriesAdded} added, {result.EntriesUpdated} updated)."
                            });

                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"La base de clés nklibs.db a été mise à jour depuis NativeAccess.xml local.\n\n• Entrées totales : {result.TotalEntries}\n• Ajoutées : {result.EntriesAdded}\n• Mises à jour : {result.EntriesUpdated}",
                                    "Mise à jour nklibs.db réussie",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            });
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"Échec de la lecture de NativeAccess.xml :\n\n{ex.Message}",
                                    "Erreur de mise à jour nklibs.db",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Error);
                            });
                            throw;
                        }
                    });
                break;

            case Views.KeyDatabaseUpdateSource.CustomXml:
                string customXml = dialog.SelectedXmlPath!;
                task = new UserTask(
                    $"Update Key Database ({Path.GetFileName(customXml)})",
                    "DatabaseUpdate",
                    customXml,
                    targetDb,
                    async (prog, ct) =>
                    {
                        try
                        {
                            prog.Report(new TaskProgress { Message = $"Parsing {Path.GetFileName(customXml)} and updating nklibs.db..." });
                            var result = await Task.Run(() => NkxKeyDatabase.UpdateFromNativeAccessXml(customXml, targetDb), ct);
                            prog.Report(new TaskProgress
                            {
                                Percentage = 100,
                                Message = $"Updated nklibs.db from custom XML: {result.TotalEntries} total entries ({result.EntriesAdded} added, {result.EntriesUpdated} updated)."
                            });

                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"La base de clés nklibs.db a été mise à jour depuis le fichier XML personnalisé.\n\n• Entrées totales : {result.TotalEntries}\n• Ajoutées : {result.EntriesAdded}\n• Mises à jour : {result.EntriesUpdated}",
                                    "Mise à jour nklibs.db réussie",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            });
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                MessageBox.Show(
                                    System.Windows.Application.Current.MainWindow,
                                    $"Échec du traitement du fichier XML personnalisé :\n\n{ex.Message}",
                                    "Erreur de mise à jour nklibs.db",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Error);
                            });
                            throw;
                        }
                    });
                break;

            default:
                return;
        }

        TaskQueue.Default.Enqueue(task);
        StatusText = "Enqueued key database update task.";
    }

    [RelayCommand]
    public void PinToQuickAccess(string? path)
    {
        path ??= Explorer.SelectedItem?.FullPath ?? Explorer.CurrentPathDisplay;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return;

        string normalized = Path.GetFullPath(path);
        if (_quickAccessNode.Children.Any(c => string.Equals(c.Location.DiskPath, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = $"'{Path.GetFileName(normalized)}' is already in Quick Access";
            return;
        }

        string title = Path.GetFileName(normalized);
        if (string.IsNullOrEmpty(title)) title = normalized;

        var node = new NavigationNode(
            title,
            new NavigationLocation { DiskPath = normalized, VirtualSubPath = string.Empty },
            "IconFolderFavorite",
            isExpandable: true
        )
        {
            IsQuickAccessItem = true
        };

        _quickAccessNode.Children.Add(node);
        StatusText = $"Pinned '{title}' to Quick Access";
        SaveQuickAccessSettings();
    }

    [RelayCommand]
    public void UnpinFromQuickAccess(object? target)
    {
        NavigationNode? nodeToRemove = null;

        if (target is NavigationNode node)
        {
            nodeToRemove = node;
        }
        else if (target is string path && !string.IsNullOrWhiteSpace(path))
        {
            string norm = Path.GetFullPath(path);
            nodeToRemove = _quickAccessNode.Children.FirstOrDefault(c => string.Equals(c.Location.DiskPath, norm, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            string? currentPath = Explorer.SelectedItem?.FullPath ?? Explorer.CurrentPathDisplay;
            if (!string.IsNullOrWhiteSpace(currentPath))
            {
                string norm = Path.GetFullPath(currentPath);
                nodeToRemove = _quickAccessNode.Children.FirstOrDefault(c => string.Equals(c.Location.DiskPath, norm, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (nodeToRemove != null && _quickAccessNode.Children.Contains(nodeToRemove))
        {
            _quickAccessNode.Children.Remove(nodeToRemove);
            StatusText = $"Removed '{nodeToRemove.Title}' from Quick Access";
            SaveQuickAccessSettings();
        }
    }

    private void SaveQuickAccessSettings()
    {
        try
        {
            var settings = ThemeManager.LoadSettings();
            settings.QuickAccessPaths = _quickAccessNode.Children
                .Select(c => c.Location.DiskPath)
                .Where(p => !string.IsNullOrEmpty(p))
                .ToList();
            ThemeManager.SaveSettings(settings);
        }
        catch { }
    }

    private void InitializeNavigationTree()
    {
        NavigationNodes.Clear();

        // 1. Quick Access Group
        _quickAccessNode = new NavigationNode(NavigationTitles.QuickAccess, new NavigationLocation(), "IconQuickAccess")
        {
            IsExpanded = true,
            IsQuickAccessGroup = true
        };

        var settings = ThemeManager.LoadSettings();
        List<string> pathsToLoad = settings.QuickAccessPaths ?? new List<string>();

        foreach (var p in pathsToLoad)
        {
            if (Directory.Exists(p) || File.Exists(p))
            {
                string title = Path.GetFileName(p);
                if (string.IsNullOrEmpty(title)) title = p;

                _quickAccessNode.Children.Add(new NavigationNode(
                    title,
                    new NavigationLocation { DiskPath = p, VirtualSubPath = string.Empty },
                    "IconFolderFavorite",
                    isExpandable: true
                ) { IsQuickAccessItem = true });
            }
        }

        NavigationNodes.Add(_quickAccessNode);

        // 2. Recent folders (maintained while RememberLastFolders is on)
        _recentNode = new NavigationNode(NavigationTitles.RecentFolders, new NavigationLocation(), "IconQuickAccess")
        {
            IsExpanded = true,
            IsRecentGroup = true
        };

        NavigationNodes.Add(_recentNode);
        RefreshRecentFoldersNode(settings.RecentFolders, prune: true);

        // 3. This PC & Drives
        _thisPcNode = new NavigationNode(NavigationTitles.ThisPc, new NavigationLocation(), "IconPc")
        {
            IsExpanded = true
        };

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady) continue;
            string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                ? $"{drive.Name.TrimEnd('\\')}"
                : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";

            _thisPcNode.Children.Add(new NavigationNode(
                label,
                new NavigationLocation { DiskPath = drive.RootDirectory.FullName },
                "IconDrive",
                isExpandable: true
            ));
        }

        NavigationNodes.Add(_thisPcNode);
    }

    private void OnRecentFoldersChanged(IReadOnlyList<string> folders) => RefreshRecentFoldersNode(folders);

    /// <summary>Removes one entry from the "Recent folders" list and refreshes the group.</summary>
    public void RemoveFromRecentFolders(NavigationNode? node)
    {
        if (node == null || string.IsNullOrWhiteSpace(node.Location.DiskPath)) return;

        var settings = ThemeManager.LoadSettings();
        var current = settings.RecentFolders ?? new List<string>();
        var remaining = current
            .Where(p => !string.Equals(p, node.Location.DiskPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (remaining.Count == current.Count) return;

        settings.RecentFolders = remaining;
        try
        {
            ThemeManager.SaveSettings(settings);
        }
        catch
        {
            // Settings are a convenience here: the tree must still drop the entry.
        }

        RefreshRecentFoldersNode(remaining);
        StatusText = $"Removed '{node.Title}' from recent folders";
    }

    /// <summary>Re-reads the three group titles after a language change, in place.</summary>
    private void UpdateNavigationTitles()
    {
        if (_quickAccessNode != null) _quickAccessNode.Title = NavigationTitles.QuickAccess;
        if (_recentNode != null) _recentNode.Title = NavigationTitles.RecentFolders;
        if (_thisPcNode != null) _thisPcNode.Title = NavigationTitles.ThisPc;
    }

    /// <summary>Localized titles of the navigation tree groups, with an English fallback.</summary>
    private static class NavigationTitles
    {
        public static string QuickAccess => LocalizationManager.GetString("Loc_Nav_QuickAccess", "Quick Access");
        public static string RecentFolders => LocalizationManager.GetString("Loc_Nav_RecentFolders", "Recent folders");
        public static string ThisPc => LocalizationManager.GetString("Loc_Nav_ThisPc", "This PC");
    }

    /// <summary>
    /// Rebuilds the children of the "Recent folders" node in place. Only the load and import
    /// paths probe the disk (<paramref name="prune"/>); a navigation rebuilds from the list it
    /// just produced, so browsing never waits on a disconnected share.
    /// </summary>
    private void RefreshRecentFoldersNode(IReadOnlyList<string>? folders, bool prune = false)
    {
        if (_recentNode == null) return;

        var source = folders ?? ThemeManager.LoadSettings().RecentFolders;
        IReadOnlyList<string> entries = prune ? RecentFolders.Prune(source) : (source ?? Array.Empty<string>());

        _recentNode.Children.Clear();

        foreach (string folder in entries)
        {
            string title = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(title)) title = folder;

            // Flat shortcut: recent folders are destinations, not branches of the tree.
            _recentNode.Children.Add(new NavigationNode(
                title,
                new NavigationLocation { DiskPath = folder, VirtualSubPath = string.Empty },
                "IconFolder")
            {
                IsRecentItem = true
            });
        }
    }
}
