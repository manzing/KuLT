namespace KLT.App.ViewModels;

using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Explorer;
using KLT.Application.Inspector;
using KLT.Application.Nki;

public partial class InspectorViewModel : ObservableObject
{
    private readonly ExplorerService _explorerService;
    private CancellationTokenSource? _inspectCts;
    private CancellationTokenSource? _analyzeCts;
    private ExplorerItem? _currentInspectedAudioItem;
    private ExplorerItem? _currentSingleItem;

    public AudioPlayerViewModel AudioPlayer { get; }

    [ObservableProperty]
    private InspectorModel? _model;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private NkiAnalysisReport? _nkiAnalysis;

    [ObservableProperty]
    private bool _isAnalyzingNki;

    public bool HasPlayableAudio => Model?.HasAudioDetails == true && _currentInspectedAudioItem != null;
    public bool HasSingleFile => _currentSingleItem != null && !_currentSingleItem.IsDirectory;
    public bool HasNkiFile => _currentSingleItem != null && !_currentSingleItem.IsDirectory &&
                              (_currentSingleItem.Kind == ItemKind.NkiFile ||
                               _currentSingleItem.FullPath.EndsWith(".nki", StringComparison.OrdinalIgnoreCase) ||
                               _currentSingleItem.FullPath.EndsWith(".nkm", StringComparison.OrdinalIgnoreCase));
    public bool HasNkiAnalysis => NkiAnalysis != null;
    public bool HasNkiAnalysisSuccess => NkiAnalysis != null && NkiAnalysis.IsSuccess;
    public bool HasNkiAnalysisError => NkiAnalysis != null && !NkiAnalysis.IsSuccess;

    public InspectorViewModel(ExplorerService explorerService, AudioPlayerViewModel? audioPlayer = null)
    {
        _explorerService = explorerService;
        AudioPlayer = audioPlayer ?? new AudioPlayerViewModel();
    }

    [RelayCommand]
    public async Task PlayInspectedAudioAsync()
    {
        if (_currentInspectedAudioItem != null)
        {
            await AudioPlayer.PlayAudioItemAsync(_currentInspectedAudioItem, _explorerService);
        }
    }

    [RelayCommand]
    public async Task OpenFileDefaultAsync()
    {
        if (_currentSingleItem != null)
        {
            await FileLauncherService.OpenFileDefaultAsync(_currentSingleItem, _explorerService);
        }
    }

    [RelayCommand]
    public async Task OpenFileWithAsync()
    {
        if (_currentSingleItem != null)
        {
            await FileLauncherService.OpenFileWithDialogAsync(_currentSingleItem, _explorerService);
        }
    }

    [RelayCommand]
    public void OpenContainingFolder()
    {
        if (_currentSingleItem != null)
        {
            FileLauncherService.OpenContainingFolder(_currentSingleItem);
        }
    }

    [RelayCommand]
    public async Task AnalyzeInstrumentAsync()
    {
        if (!HasNkiFile || _currentSingleItem == null)
            return;

        _analyzeCts?.Cancel();
        _analyzeCts = new CancellationTokenSource();
        var ct = _analyzeCts.Token;

        IsAnalyzingNki = true;
        NkiAnalysis = null;
        NotifyNkiAnalysisChanged();

        try
        {
            var report = await NkiAnalyzerService.AnalyzeAsync(_currentSingleItem.FullPath, cancellationToken: ct);
            if (!ct.IsCancellationRequested)
            {
                NkiAnalysis = report;
                NotifyNkiAnalysisChanged();
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancelled
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsAnalyzingNki = false;
            }
        }
    }

    private void NotifyNkiAnalysisChanged()
    {
        OnPropertyChanged(nameof(HasNkiAnalysis));
        OnPropertyChanged(nameof(HasNkiAnalysisSuccess));
        OnPropertyChanged(nameof(HasNkiAnalysisError));
    }

    public async Task UpdateSelectionAsync(IReadOnlyList<ExplorerItem> selectedItems)
    {
        _inspectCts?.Cancel();
        _analyzeCts?.Cancel();
        _inspectCts = new CancellationTokenSource();
        var ct = _inspectCts.Token;

        NkiAnalysis = null;
        IsAnalyzingNki = false;
        NotifyNkiAnalysisChanged();

        _currentSingleItem = (selectedItems.Count == 1) ? selectedItems[0] : null;
        _currentInspectedAudioItem = (_currentSingleItem != null && _currentSingleItem.Kind == ItemKind.AudioFile)
            ? _currentSingleItem
            : null;

        IsLoading = true;
        try
        {
            var result = await InspectorService.InspectAsync(selectedItems, _explorerService);
            if (!ct.IsCancellationRequested)
            {
                Model = result;
                OnPropertyChanged(nameof(HasPlayableAudio));
                OnPropertyChanged(nameof(HasSingleFile));
                OnPropertyChanged(nameof(HasNkiFile));
            }
        }
        catch
        {
            // Ignore cancelled
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }
}
