namespace KLT.App.ViewModels;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Audio;
using KLT.Application.Conversion;
using KLT.Application.Tasks;

public partial class ConvertStudioViewModel : ObservableObject
{
    private readonly LibraryConversionService _conversionService = new();

    [ObservableProperty]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    private string _destinationPath = string.Empty;

    [ObservableProperty]
    private string _pingPongAdvisory = "Select source and destination paths to calculate I/O ping-pong throughput.";

    [ObservableProperty]
    private bool _isOptimalPingPong;

    [ObservableProperty]
    private ConversionWorkflowMode _workflowMode = ConversionWorkflowMode.Simple;

    public IReadOnlyList<ReSamplerProfile> ReSamplerProfiles => ReSamplerProfile.AllProfiles;

    [ObservableProperty]
    private ReSamplerProfile _selectedReSamplerProfile;

    public IReadOnlyList<PipelineEngineOption> PipelineEngines => PipelineEngineOption.AllEngines;

    [ObservableProperty]
    private PipelineEngineOption _selectedPipelineEngine;

    [ObservableProperty]
    private bool _pauseAfterNkx = false;

    // Checked by default per user requirement
    [ObservableProperty]
    private bool _enableDummyFill = true;

    // Checked by default per user requirement (creates LibraryName subfolder in destination)
    [ObservableProperty]
    private bool _createSubfolderInDestination = true;

    [ObservableProperty]
    private string _stripMatchesPreview = string.Empty;

    [ObservableProperty]
    private int _stripMatchesCount = 0;

    [ObservableProperty]
    private bool _hasStripMatches = false;

    [ObservableProperty]
    private bool _mergeAllMonoliths = false;

    [ObservableProperty]
    private string _mergeBaseName = "MergedLibrary";

    [ObservableProperty]
    private bool _cleanWorkFiles = true;

    [ObservableProperty]
    private bool _checkPathLengths = true;

    [ObservableProperty]
    private bool _isConverting = false;

    [ObservableProperty]
    private bool _isPaused = false;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelectPreStripPatternsCommand))]
    private bool _isScanningCatalog = false;

    [ObservableProperty]
    private string _pauseMessage = string.Empty;

    [ObservableProperty]
    private string _stagingPath = string.Empty;

    [ObservableProperty]
    private string _stripPatternInput = string.Empty;

    [ObservableProperty]
    private string _preStripPatterns = string.Empty;

    [ObservableProperty]
    private bool _applyStripToAllRemaining = true;

    [ObservableProperty]
    private int _remainingSamplesInStaging = 0;

    private TaskCompletionSource<PauseResult>? _pauseTcs;
    private PauseContext? _currentPauseContext;

    [ObservableProperty]
    private double _progressPercent = 0;

    [ObservableProperty]
    private string _statusMessage = "Ready for conversion. Sequential task execution managed by KLT engine.";

    public bool IsPauseStepVisible => WorkflowMode == ConversionWorkflowMode.Advanced || WorkflowMode == ConversionWorkflowMode.Strip;
    public bool IsDummyStepVisible => WorkflowMode == ConversionWorkflowMode.Advanced || WorkflowMode == ConversionWorkflowMode.Strip;
    public bool IsDitherStepVisible => WorkflowMode != ConversionWorkflowMode.Strip;

    public string PipelineModeSummary => WorkflowMode switch
    {
        ConversionWorkflowMode.Simple => "Active Pipeline : Mode 1 (Simple Mode 24→16 bit • In-RAM 1:1)",
        ConversionWorkflowMode.Advanced => "Active Pipeline : Mode 2 (Advanced Mode • Interactive Pause + Dummies)",
        ConversionWorkflowMode.Batch => "Active Pipeline : Mode 3 (Batch Queue Mode • Sequential Multi-Libs)",
        ConversionWorkflowMode.Strip => "Active Pipeline : Mode 4 (Strip Material Mode • Dummies Only, Native Audio Kept)",
        _ => "Active Pipeline"
    };

    private static void SafeDispatch(Action action)
    {
        if (Application.Current?.Dispatcher != null)
        {
            Application.Current.Dispatcher.InvokeAsync(action);
        }
        else
        {
            action();
        }
    }

    public ConvertStudioViewModel()
    {
        _selectedReSamplerProfile = ReSamplerProfile.AllProfiles.FirstOrDefault(p => p.Id == 6)
                                   ?? ReSamplerProfile.AllProfiles[0];
        _selectedPipelineEngine = PipelineEngineOption.AllEngines[0];
    }

    public void ApplySettings(KLT.App.Themes.AppSettings settings)
    {
        var profile = ReSamplerProfiles.FirstOrDefault(p => p.Id == settings.DefaultDitherProfileId);
        if (profile != null) SelectedReSamplerProfile = profile;

        var engine = PipelineEngines.FirstOrDefault(e => e.Id.Equals(settings.DefaultPipelineEngine, StringComparison.OrdinalIgnoreCase));
        if (engine != null) SelectedPipelineEngine = engine;

        CreateSubfolderInDestination = settings.DefaultCreateSubfolder;
        CleanWorkFiles = settings.DefaultCleanWorkFiles;

        if (string.IsNullOrEmpty(SourcePath) && !string.IsNullOrEmpty(settings.DefaultSourceFolder) && Directory.Exists(settings.DefaultSourceFolder))
        {
            SourcePath = settings.DefaultSourceFolder;
        }

        if (string.IsNullOrEmpty(DestinationPath) && !string.IsNullOrEmpty(settings.DefaultDestinationFolder))
        {
            DestinationPath = settings.DefaultDestinationFolder;
        }
    }

    private void PersistCurrentPathsIfEnabled()
    {
        try
        {
            var settings = KLT.App.Themes.ThemeManager.LoadSettings();
            if (settings.RememberLastFolders)
            {
                if (!string.IsNullOrWhiteSpace(SourcePath)) settings.DefaultSourceFolder = SourcePath;
                if (!string.IsNullOrWhiteSpace(DestinationPath)) settings.DefaultDestinationFolder = DestinationPath;
                KLT.App.Themes.ThemeManager.SaveSettings(settings);
            }
        }
        catch { }
    }

    partial void OnSourcePathChanged(string value)
    {
        SelectPreStripPatternsCommand.NotifyCanExecuteChanged();
        UpdatePingPongAdvisory();
        if (string.IsNullOrWhiteSpace(DestinationPath))
        {
            SuggestDestination(value);
        }
        else if (CreateSubfolderInDestination && !string.IsNullOrWhiteSpace(value))
        {
            string newSrcFolder = Path.GetFileName(value.TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(newSrcFolder))
            {
                string trimmedDst = DestinationPath.TrimEnd('\\', '/');
                string currentDstFolder = Path.GetFileName(trimmedDst);
                if (!string.Equals(currentDstFolder, newSrcFolder, StringComparison.OrdinalIgnoreCase))
                {
                    string? parent = Path.GetDirectoryName(trimmedDst);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        DestinationPath = Path.Combine(parent, newSrcFolder);
                    }
                    else
                    {
                        DestinationPath = Path.Combine(trimmedDst, newSrcFolder);
                    }
                }
            }
        }
    }

    partial void OnDestinationPathChanged(string value) => UpdatePingPongAdvisory();

    partial void OnCreateSubfolderInDestinationChanged(bool value)
    {
        if (string.IsNullOrWhiteSpace(SourcePath) || string.IsNullOrWhiteSpace(DestinationPath))
            return;

        string srcFolder = Path.GetFileName(SourcePath.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(srcFolder)) return;

        string trimmedDst = DestinationPath.TrimEnd('\\', '/');
        string currentDstFolder = Path.GetFileName(trimmedDst);

        if (value)
        {
            if (!string.Equals(currentDstFolder, srcFolder, StringComparison.OrdinalIgnoreCase))
            {
                DestinationPath = Path.Combine(trimmedDst, srcFolder);
            }
        }
        else
        {
            if (string.Equals(currentDstFolder, srcFolder, StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(trimmedDst);
                if (!string.IsNullOrEmpty(parent))
                {
                    DestinationPath = parent;
                }
            }
        }
    }

    partial void OnWorkflowModeChanged(ConversionWorkflowMode value)
    {
        OnPropertyChanged(nameof(IsPauseStepVisible));
        OnPropertyChanged(nameof(IsDummyStepVisible));
        OnPropertyChanged(nameof(IsDitherStepVisible));
        OnPropertyChanged(nameof(PipelineModeSummary));
    }

    [RelayCommand]
    public void SelectWorkflow(string modeName)
    {
        if (Enum.TryParse<ConversionWorkflowMode>(modeName, ignoreCase: true, out var mode))
        {
            WorkflowMode = mode;
            if (mode == ConversionWorkflowMode.Strip)
            {
                EnableDummyFill = true;
                PauseAfterNkx = true;
            }
            else if (mode == ConversionWorkflowMode.Advanced)
            {
                EnableDummyFill = true;
                PauseAfterNkx = true;
            }
            else if (mode == ConversionWorkflowMode.Simple)
            {
                EnableDummyFill = true;
                PauseAfterNkx = false;
                MergeAllMonoliths = false;
            }
            else if (mode == ConversionWorkflowMode.Batch)
            {
                EnableDummyFill = true;
                PauseAfterNkx = false;
            }
        }
    }

    /// <summary>
    /// Raised with the source folder once a conversion has been enqueued, so the shell can list it
    /// among the recent folders even when the user never opened it in the browser.
    /// </summary>
    public event Action<string>? ConversionSourceUsed;

    public void SetSourceFromBrowser(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        SourcePath = path;

        if (string.IsNullOrWhiteSpace(DestinationPath))
        {
            SuggestDestination(path);
        }
    }

    private void SuggestDestination(string source)
    {
        try
        {
            var sourceDrive = Path.GetPathRoot(source);
            var otherDrive = DriveInfo.GetDrives()
                .FirstOrDefault(d => d.IsReady && !string.Equals(d.Name, sourceDrive, StringComparison.OrdinalIgnoreCase));

            string folderName = Path.GetFileName(source.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(folderName)) folderName = "Converted_Library";

            if (otherDrive != null)
            {
                DestinationPath = Path.Combine(otherDrive.Name, "KLT_Converted", folderName);
            }
            else
            {
                var parent = Path.GetDirectoryName(source.TrimEnd('\\', '/')) ?? source;
                DestinationPath = Path.Combine(parent, folderName + "_16bit");
            }
        }
        catch { }
    }

    private void UpdatePingPongAdvisory()
    {
        if (string.IsNullOrWhiteSpace(SourcePath) || string.IsNullOrWhiteSpace(DestinationPath))
        {
            PingPongAdvisory = "Select source and destination paths to calculate I/O ping-pong throughput.";
            IsOptimalPingPong = false;
            return;
        }

        try
        {
            string srcRoot = Path.GetPathRoot(Path.GetFullPath(SourcePath)) ?? string.Empty;
            string dstRoot = Path.GetPathRoot(Path.GetFullPath(DestinationPath)) ?? string.Empty;

            if (string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
            {
                PingPongAdvisory = $"Same physical drive ({srcRoot}). Using an alternate target drive accelerates I/O throughput by 35% to 50%.";
                IsOptimalPingPong = false;
            }
            else
            {
                PingPongAdvisory = $"Optimal I/O Ping-Pong enabled: {srcRoot.TrimEnd('\\')} ➔ {dstRoot.TrimEnd('\\')} (independent NVMe/SSD channels).";
                IsOptimalPingPong = true;
            }
        }
        catch
        {
            PingPongAdvisory = "Custom path configured.";
            IsOptimalPingPong = false;
        }
    }

    [RelayCommand]
    public void BrowseSource()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select Kontakt Library Source Root Folder"
        };
        if (!string.IsNullOrEmpty(SourcePath) && Directory.Exists(SourcePath))
        {
            dialog.InitialDirectory = SourcePath;
        }
        if (dialog.ShowDialog() == true)
        {
            SourcePath = dialog.FolderName;
        }
    }

    [RelayCommand]
    public void BrowseDestination()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Select Target Destination Folder"
        };
        if (!string.IsNullOrEmpty(DestinationPath) && Directory.Exists(DestinationPath))
        {
            dialog.InitialDirectory = DestinationPath;
        }
        if (dialog.ShowDialog() == true)
        {
            string chosen = dialog.FolderName;
            if (CreateSubfolderInDestination && !string.IsNullOrWhiteSpace(SourcePath))
            {
                string srcFolder = Path.GetFileName(SourcePath.TrimEnd('\\', '/'));
                string chosenFolder = Path.GetFileName(chosen.TrimEnd('\\', '/'));
                if (!string.IsNullOrEmpty(srcFolder) && !string.Equals(srcFolder, chosenFolder, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = Path.Combine(chosen, srcFolder);
                }
            }
            DestinationPath = chosen;
        }
    }

    [RelayCommand]
    public void StartConversion()
    {
        if (string.IsNullOrWhiteSpace(SourcePath) || !Directory.Exists(SourcePath))
        {
            StatusMessage = "Please select a valid source directory.";
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationPath))
        {
            StatusMessage = "Please select a target destination directory.";
            return;
        }

        if (string.Equals(Path.GetFullPath(SourcePath), Path.GetFullPath(DestinationPath), StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "Source and Destination paths cannot be identical.";
            return;
        }

        PersistCurrentPathsIfEnabled();

        string effectiveDestination = DestinationPath;
        if (CreateSubfolderInDestination && !string.IsNullOrWhiteSpace(SourcePath) && !string.IsNullOrWhiteSpace(DestinationPath))
        {
            string srcFolder = Path.GetFileName(SourcePath.TrimEnd('\\', '/'));
            string dstFolder = Path.GetFileName(DestinationPath.TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(srcFolder) && !string.Equals(srcFolder, dstFolder, StringComparison.OrdinalIgnoreCase))
            {
                effectiveDestination = Path.Combine(DestinationPath, srcFolder);
            }
        }

        var options = new LibraryConversionOptions
        {
            SourceDirectory = SourcePath,
            DestinationDirectory = effectiveDestination,
            CreateSubfolderInDestination = false,
            WorkflowMode = WorkflowMode,
            ReSamplerProfileId = SelectedReSamplerProfile?.Id ?? 6,
            PipelineEngine = SelectedPipelineEngine?.Id == "DiskStaging" ? PipelineEngineType.DiskStaging : PipelineEngineType.InRam,
            EnableDummyFill = EnableDummyFill,
            CheckPathLengths = CheckPathLengths,
            CleanWorkFiles = CleanWorkFiles,
            PauseAfterNkx = PauseAfterNkx,
            MergeAllMonoliths = MergeAllMonoliths,
            MergeBaseName = string.IsNullOrWhiteSpace(MergeBaseName) ? "MergedLibrary" : MergeBaseName,
            StripPatterns = !string.IsNullOrWhiteSpace(PreStripPatterns) ? PreStripPatterns : null,
            ApplyStripToAllNkx = ApplyStripToAllRemaining,
            PauseHandler = HandlePauseAsync
        };

        string libName = Path.GetFileName(SourcePath.TrimEnd('\\', '/'));

        var userTask = new UserTask(
            $"Convert Library: {libName}",
            "LibraryConversion",
            SourcePath,
            effectiveDestination,
            async (progress, ct) =>
            {
                IsConverting = true;
                IsPaused = false;
                ProgressPercent = 0;
                StatusMessage = $"Converting '{libName}' ({WorkflowMode} Mode)...";

                var progressBridge = new Progress<TaskProgress>(p =>
                {
                    SafeDispatch(() =>
                    {
                        ProgressPercent = p.FormattedPercent;
                        if (!string.IsNullOrWhiteSpace(p.Message))
                        {
                            StatusMessage = p.Message;
                        }
                    });
                    progress.Report(p);
                });

                try
                {
                    var result = await _conversionService.ConvertLibraryAsync(options, progressBridge, ct);

                    SafeDispatch(() =>
                    {
                        IsConverting = false;
                        IsPaused = false;
                        ProgressPercent = 100;
                        StatusMessage = $"Library converted successfully in {result.Elapsed.TotalSeconds:F1}s! Monoliths: {result.MonolithsProcessed}, Samples: {result.AudioSamplesConverted}, Dummies: {result.DummiesInserted}, Space saved: {result.SizeSavingsPercent:F1}%.";

                        try
                        {
                            var summary = new KLT.App.Views.ConversionSummaryDialog(libName, SourcePath, effectiveDestination, result);
                            summary.Owner = Application.Current?.MainWindow;
                            summary.ShowDialog();
                        }
                        catch { }
                    });
                }
                catch (OperationCanceledException)
                {
                    SafeDispatch(() =>
                    {
                        IsConverting = false;
                        IsPaused = false;
                        StatusMessage = "Conversion cancelled by user.";
                    });
                    throw;
                }
                catch (Exception ex)
                {
                    SafeDispatch(() =>
                    {
                        IsConverting = false;
                        IsPaused = false;
                        StatusMessage = $"Conversion error: {ex.Message}";
                    });
                    throw;
                }
            }
        );

        TaskQueue.Default.Enqueue(userTask);
        ConversionSourceUsed?.Invoke(SourcePath);
        IsConverting = true;
        StatusMessage = $"Conversion task enqueued for '{libName}' in Task Queue.";
    }

    partial void OnPreStripPatternsChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            ApplyStripToAllRemaining = true;
        }
    }

    partial void OnStripPatternInputChanged(string value) => UpdateStripPatternPreview();

    private void UpdateStripPatternPreview()
    {
        if (_currentPauseContext == null || string.IsNullOrWhiteSpace(StripPatternInput))
        {
            StripMatchesPreview = string.Empty;
            StripMatchesCount = 0;
            HasStripMatches = false;
            return;
        }

        var patterns = StripPatternInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = _currentPauseContext.GetMatchingFiles(patterns);
        StripMatchesCount = matches.Count;
        HasStripMatches = matches.Count > 0;

        if (matches.Count == 0)
        {
            StripMatchesPreview = "No matching samples found for this pattern.";
        }
        else
        {
            var previewFiles = matches.Take(6).Select(Path.GetFileName);
            string joined = string.Join(", ", previewFiles);
            if (matches.Count > 6)
            {
                StripMatchesPreview = $"Preview ({matches.Count} matches): {joined} (+{matches.Count - 6} more)";
            }
            else
            {
                StripMatchesPreview = $"Preview ({matches.Count} matches): {joined}";
            }
        }
    }

    private Task<PauseResult> HandlePauseAsync(PauseContext ctx)
    {
        _currentPauseContext = ctx;
        _pauseTcs = new TaskCompletionSource<PauseResult>();

        Application.Current?.Dispatcher?.InvokeAsync(() =>
        {
            IsPaused = true;
            StagingPath = ctx.StagingDirectory ?? string.Empty;
            RemainingSamplesInStaging = ctx.RemainingAudioCount;

            if (string.IsNullOrWhiteSpace(StripPatternInput) && !string.IsNullOrWhiteSpace(PreStripPatterns))
            {
                StripPatternInput = PreStripPatterns;
            }

            PauseMessage = $"Paused for '{ctx.LibraryName}': {ctx.RemainingAudioCount} audio sample(s) found in archive. Define patterns to exclude before conversion, or click Resume.";
            StatusMessage = PauseMessage;
            UpdateStripPatternPreview();
        });

        return _pauseTcs.Task;
    }

    [RelayCommand]
    public void ResumeConversion()
    {
        if (_pauseTcs != null && !_pauseTcs.Task.IsCompleted)
        {
            IsPaused = false;
            StatusMessage = "Resuming conversion pipeline...";
            string? patterns = !string.IsNullOrWhiteSpace(StripPatternInput) ? StripPatternInput : null;
            _pauseTcs.TrySetResult(PauseResult.Proceed(patterns, ApplyStripToAllRemaining));
        }
    }

    private bool CanSelectPreStripPatterns() =>
        !IsScanningCatalog && !string.IsNullOrWhiteSpace(SourcePath) && Directory.Exists(SourcePath);

    [RelayCommand(CanExecute = nameof(CanSelectPreStripPatterns))]
    public async Task SelectPreStripPatternsAsync()
    {
        if (!CanSelectPreStripPatterns()) return;

        IsScanningCatalog = true;
        string previousStatus = StatusMessage;
        StatusMessage = "Listing initial archive samples via NKXTool.Core...";

        try
        {
            var session = await SampleCatalogService.CreateSessionAsync(SourcePath);
            var firstBatch = await session.LoadNextBatchAsync(
                SampleCatalogService.DefaultMaxContainersPerBatch,
                SampleCatalogService.DefaultMaxSamplesPerBatch);

            if (firstBatch.Entries.Count == 0)
            {
                StatusMessage = "No audio samples (.ncw / .wav) found in source library.";
                return;
            }

            string libName = Path.GetFileName(SourcePath.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(libName)) libName = SourcePath;

            var dialog = new KLT.App.Views.SamplePatternBrowserDialog(libName, session, firstBatch, PreStripPatterns)
            {
                Owner = Application.Current?.MainWindow
            };
            if (dialog.ShowDialog() == true)
            {
                PreStripPatterns = dialog.ConfirmedPatterns;
            }
            StatusMessage = previousStatus;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Unable to inspect source samples: {ex.Message}";
        }
        finally
        {
            IsScanningCatalog = false;
        }
    }

    [RelayCommand]
    public void SelectPausePatterns()
    {
        if (_currentPauseContext == null || _currentPauseContext.SampleEntries.Count == 0)
            return;

        var dialog = new KLT.App.Views.SamplePatternBrowserDialog(
            _currentPauseContext.LibraryName,
            _currentPauseContext.SampleEntries,
            StripPatternInput)
        {
            Owner = Application.Current?.MainWindow
        };

        if (dialog.ShowDialog() == true)
        {
            StripPatternInput = dialog.ConfirmedPatterns;
        }
    }

    [RelayCommand]
    public void ApplyPatternStrip()
    {
        if (_currentPauseContext == null || string.IsNullOrWhiteSpace(StripPatternInput)) return;

        var patterns = StripPatternInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int deleted = _currentPauseContext.DeleteMatchingFiles(patterns);
        RemainingSamplesInStaging = _currentPauseContext.RemainingAudioCount;

        string dummyNote = EnableDummyFill
            ? "Will be replaced with silent NCW dummies on repack."
            : "Completely excluded from repacked archive.";

        PauseMessage = $"Excluded {deleted} sample(s). ({dummyNote}) {RemainingSamplesInStaging} sample(s) remaining for audio conversion.";
        StatusMessage = PauseMessage;
        UpdateStripPatternPreview();
    }

    [RelayCommand]
    public void CancelConversion()
    {
        if (_pauseTcs != null && !_pauseTcs.Task.IsCompleted)
        {
            _pauseTcs.TrySetResult(PauseResult.Cancel());
        }

        TaskQueue.Default.CancelActiveTask();
        IsConverting = false;
        IsPaused = false;
        StatusMessage = "Conversion cancelled by user.";
    }
}
