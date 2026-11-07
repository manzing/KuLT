namespace KLT.App.ViewModels;

using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Explorer;
using KLT.Application.Inspector;

public partial class InspectorViewModel : ObservableObject
{
    private readonly ExplorerService _explorerService;
    private CancellationTokenSource? _inspectCts;
    private ExplorerItem? _currentInspectedAudioItem;
    private ExplorerItem? _currentSingleItem;

    public AudioPlayerViewModel AudioPlayer { get; }

    [ObservableProperty]
    private InspectorModel? _model;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isVisible = true;

    public bool HasPlayableAudio => Model?.HasAudioDetails == true && _currentInspectedAudioItem != null;
    public bool HasSingleFile => _currentSingleItem != null && !_currentSingleItem.IsDirectory;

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

    public async Task UpdateSelectionAsync(IReadOnlyList<ExplorerItem> selectedItems)
    {
        _inspectCts?.Cancel();
        _inspectCts = new CancellationTokenSource();
        var ct = _inspectCts.Token;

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
