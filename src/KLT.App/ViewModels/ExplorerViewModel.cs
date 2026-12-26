namespace KLT.App.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Explorer;

public partial class ExplorerViewModel : ObservableObject
{
    private readonly ExplorerService _explorerService;
    private readonly InspectorViewModel _inspectorViewModel;
    private readonly SynchronizationContext? _syncContext;
    private int _loadGeneration;

    public ExplorerService Service => _explorerService;
    public NavigationLocation CurrentLocation => _explorerService.CurrentLocation;

    [ObservableProperty]
    private string _currentPathDisplay = string.Empty;

    [ObservableProperty]
    private bool _canGoBack;

    [ObservableProperty]
    private bool _canGoForward;

    [ObservableProperty]
    private bool _canGoUp;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _searchFilter = string.Empty;

    /// <summary>Opt-in: the filter also walks every subfolder of the current directory.</summary>
    [ObservableProperty]
    private bool _isRecursiveSearch;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private bool _isSearchTruncated;

    [ObservableProperty]
    private ExplorerItem? _selectedItem;

    [ObservableProperty]
    private string _statusSummary = string.Empty;

    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();
    public ObservableCollection<ExplorerItem> Items { get; } = new();
    public ObservableCollection<ExplorerItem> SelectedItems { get; } = new();
    public ObservableCollection<ExplorerItem> SearchResults { get; } = new();

    private bool _showingSearchResults;

    // The source of the search that is currently debouncing or walking; null when none is.
    private CancellationTokenSource? _searchCts;

    // Dwell tracking for the "Recent folders" list: leaving a folder only counts when the user
    // actually stayed there long enough, or when an operation was launched from it.
    private string? _dwellFolder;
    private DateTime _dwellSinceUtc;

    /// <summary>What the grid shows: the filtered folder listing, or the recursive search results.</summary>
    public object DisplayedItems => _showingSearchResults ? SearchResults : FilteredItems;

    public ICollectionView FilteredItems { get; }
    public AudioPlayerViewModel AudioPlayer { get; }

    /// <summary>Raised with the new list when the remembered folders actually change.</summary>
    public event Action<IReadOnlyList<string>>? RecentFoldersChanged;

    public ExplorerViewModel(ExplorerService explorerService, InspectorViewModel inspectorViewModel, AudioPlayerViewModel? audioPlayer = null)
    {
        _syncContext = SynchronizationContext.Current;
        _explorerService = explorerService;
        _inspectorViewModel = inspectorViewModel;
        AudioPlayer = audioPlayer ?? new AudioPlayerViewModel();

        _explorerService.LocationChanged += OnLocationChanged;

        FilteredItems = CollectionViewSource.GetDefaultView(Items);
        FilteredItems.Filter = FilterItem;
    }

    partial void OnSearchFilterChanged(string value)
    {
        if (!IsRecursiveSearch)
        {
            FilteredItems.Refresh();
            UpdateStatusSummary();
            return;
        }

        _ = ScheduleRecursiveSearchAsync();
    }

    partial void OnIsRecursiveSearchChanged(bool value)
    {
        if (!value)
        {
            CancelRecursiveSearch();
            ClearSearchResults();
            FilteredItems.Refresh();
            UpdateStatusSummary();
            return;
        }

        _ = ScheduleRecursiveSearchAsync();
    }

    /// <summary>Cancels the pending debounce or running walk; called on navigation and when the toggle is cleared.</summary>
    public void CancelRecursiveSearch()
    {
        // Cancelling only: the call that created the source disposes it in its own finally, so a
        // token can never be observed after disposal. Also, every continuation here runs on the
        // dispatcher, so this cannot race with a search completing.
        var cts = _searchCts;
        _searchCts = null;
        cts?.Cancel();
        IsSearching = false;
    }

    private async Task ScheduleRecursiveSearchAsync()
    {
        CancelRecursiveSearch();

        string query = SearchFilter.Trim();
        if (query.Length < 2)
        {
            ClearSearchResults();
            return;
        }

        string root = CurrentLocation.DiskPath;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            ClearSearchResults();
            return;
        }

        var cts = new CancellationTokenSource();
        _searchCts = cts;

        try
        {
            // Keystrokes arrive faster than a folder walk finishes: wait for a pause first.
            await Task.Delay(250, cts.Token);

            IsSearching = true;
            var result = await RecursiveSearchService
                .SearchAsync(root, query, RecursiveSearchService.DefaultMaxResults, cts.Token);

            // A newer keystroke or a navigation replaced this search: its results are stale.
            if (!ReferenceEquals(_searchCts, cts)) return;

            ApplySearchResults(result);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke or by a navigation.
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Recursive search failed in '{root}': {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
                IsSearching = false;
            }

            cts.Dispose();
        }
    }

    private void ApplySearchResults(RecursiveSearchResult result)
    {
        SearchResults.Clear();
        foreach (var item in result.Items)
        {
            SearchResults.Add(item);
        }

        IsSearchTruncated = result.IsTruncated;

        if (!_showingSearchResults)
        {
            _showingSearchResults = true;
            OnPropertyChanged(nameof(DisplayedItems));
        }

        UpdateStatusSummary();
    }

    private void ClearSearchResults()
    {
        if (SearchResults.Count > 0)
        {
            SearchResults.Clear();
        }

        IsSearchTruncated = false;

        if (_showingSearchResults)
        {
            _showingSearchResults = false;
            OnPropertyChanged(nameof(DisplayedItems));
        }

        UpdateStatusSummary();
    }

    private bool FilterItem(object obj)
    {
        if (obj is not ExplorerItem item) return false;
        if (string.IsNullOrWhiteSpace(SearchFilter)) return true;

        return item.Name.Contains(SearchFilter, StringComparison.OrdinalIgnoreCase) ||
               item.TypeDescription.Contains(SearchFilter, StringComparison.OrdinalIgnoreCase);
    }

    private async void OnLocationChanged()
    {
        try
        {
            string enteredPath = _explorerService.CurrentLocation.DiskPath;

            // Only a real stay (or an operation, see MarkFolderUsed) makes a folder "recent":
            // clicking through the tree no longer fills the list one folder per click.
            RememberPreviousFolderIfUsed(enteredPath);

            // Results belong to the folder the user just left.
            CancelRecursiveSearch();
            ClearSearchResults();

            UpdateNavigationState();
            await LoadItemsAsync();

            if (!string.IsNullOrEmpty(enteredPath) && (Directory.Exists(enteredPath) || File.Exists(enteredPath)))
            {
                var settings = KLT.App.Themes.ThemeManager.LoadSettings();
                if (settings.RememberLastFolders && settings.LastBrowserFolder != enteredPath)
                {
                    settings.LastBrowserFolder = enteredPath;
                    KLT.App.Themes.ThemeManager.SaveSettings(settings);
                }
            }
        }
        catch (Exception ex)
        {
            // Event handlers run on the dispatcher: an escaping exception would take the app down.
            System.Diagnostics.Trace.WriteLine($"Navigation to '{_explorerService.CurrentLocation.DiskPath}' failed: {ex}");
        }
    }

    /// <summary>
    /// Records the folder an operation was started from (the current folder by default), even when
    /// the user did not stay in it long enough for the dwell rule.
    /// </summary>
    public void MarkFolderUsed(string? folderPath = null)
    {
        folderPath ??= _explorerService.CurrentLocation.DiskPath;
        RememberFolder(folderPath);
    }

    private void RememberPreviousFolderIfUsed(string? enteredPath)
    {
        string? previous = _dwellFolder;
        if (string.Equals(previous, enteredPath, StringComparison.OrdinalIgnoreCase)) return;

        var dwell = DateTime.UtcNow - _dwellSinceUtc;
        _dwellFolder = enteredPath;
        _dwellSinceUtc = DateTime.UtcNow;

        if (!string.IsNullOrEmpty(previous) && RecentFolders.ShouldRemember(dwell, operationPerformed: false))
        {
            RememberFolder(previous);
        }
    }

    private bool RememberFolder(string? folderPath)
    {
        // Archives are not folders and the helper already refuses vanished paths.
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        if (NavigationLocation.IsArchiveFilePath(folderPath)) return false;

        var settings = KLT.App.Themes.ThemeManager.LoadSettings();
        if (!settings.RememberLastFolders) return false;

        var recent = RecentFolders.Add(settings.RecentFolders, folderPath);
        if (RecentFolders.SameAs(settings.RecentFolders, recent)) return false;

        settings.RecentFolders = recent;
        try
        {
            KLT.App.Themes.ThemeManager.SaveSettings(settings);
        }
        catch
        {
            // The list still updates for this session; a later save will persist it.
        }

        RecentFoldersChanged?.Invoke(recent);
        return true;
    }

    public async Task InitializeAsync(string? initialPath = null)
    {
        if (!string.IsNullOrEmpty(initialPath) && (Directory.Exists(initialPath) || File.Exists(initialPath)))
        {
            _explorerService.NavigateTo(new NavigationLocation { DiskPath = initialPath, VirtualSubPath = string.Empty });
        }
        else
        {
            // Default to This PC
            _explorerService.NavigateTo(new NavigationLocation());
        }

        UpdateNavigationState();
        await LoadItemsAsync();
    }

    public async Task OpenTargetAsync(string targetPath)
    {
        string fullPath = Path.GetFullPath(targetPath);

        if (NavigationLocation.IsArchiveFilePath(fullPath) || Directory.Exists(fullPath))
        {
            await InitializeAsync(fullPath);
            return;
        }

        if (File.Exists(fullPath))
        {
            string? parentDir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
            {
                await InitializeAsync(parentDir);

                // Select the specific file in explorer and notify inspector
                var match = Items.FirstOrDefault(i => string.Equals(i.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    SelectedItem = match;
                    OnSelectionChanged(new List<ExplorerItem> { match });
                }
                return;
            }
        }

        // Fallback default
        await InitializeAsync(fullPath);
    }

    [RelayCommand]
    public void GoBack() => _explorerService.GoBack();

    [RelayCommand]
    public void GoForward() => _explorerService.GoForward();

    [RelayCommand]
    public void GoUp() => _explorerService.GoUp();

    [RelayCommand]
    public async Task RefreshAsync() => await LoadItemsAsync();

    [RelayCommand]
    public void Navigate(NavigationLocation location) => _explorerService.NavigateTo(location);

    [RelayCommand]
    public async Task OpenItem(ExplorerItem? item)
    {
        if (item == null) return;

        // 1. Audio files -> Native internal audio player
        if (item.Kind == ItemKind.AudioFile)
        {
            await AudioPlayer.PlayAudioItemAsync(item, _explorerService);
            return;
        }

        // 2. Physical container archive -> virtually navigate inside
        if (item.IsArchive && !item.IsVirtual)
        {
            _explorerService.NavigateTo(new NavigationLocation
            {
                DiskPath = item.FullPath,
                VirtualSubPath = string.Empty
            });
            return;
        }

        // 3. Virtual directory inside archive -> navigate inside subfolder
        if (item.Kind == ItemKind.VirtualDirectory)
        {
            _explorerService.NavigateTo(new NavigationLocation
            {
                DiskPath = _explorerService.CurrentLocation.DiskPath,
                VirtualSubPath = item.VirtualPath
            });
            return;
        }

        // 4. Physical filesystem directory -> navigate inside
        if (item.IsDirectory)
        {
            _explorerService.NavigateTo(new NavigationLocation
            {
                DiskPath = item.FullPath,
                VirtualSubPath = string.Empty
            });
            return;
        }

        // 5. Documents, Images, NKI, Scripts, etc. -> Open with system default application
        try
        {
            await FileLauncherService.OpenFileDefaultAsync(item, _explorerService);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Failed to open item {item.Name}: {ex.Message}");
        }
    }

    [RelayCommand]
    public async Task PlayAudio(ExplorerItem? item)
    {
        item ??= SelectedItem;
        if (item != null && item.Kind == ItemKind.AudioFile)
        {
            await AudioPlayer.PlayAudioItemAsync(item, _explorerService);
        }
    }

    [RelayCommand]
    public async Task OpenFileDefault(ExplorerItem? item)
    {
        item ??= SelectedItem;
        if (item != null)
        {
            await FileLauncherService.OpenFileDefaultAsync(item, _explorerService);
        }
    }

    [RelayCommand]
    public async Task OpenFileWith(ExplorerItem? item)
    {
        item ??= SelectedItem;
        if (item != null)
        {
            await FileLauncherService.OpenFileWithDialogAsync(item, _explorerService);
        }
    }

    [RelayCommand]
    public void OpenContainingFolder(ExplorerItem? item)
    {
        item ??= SelectedItem;
        if (item != null)
        {
            FileLauncherService.OpenContainingFolder(item);
        }
    }

    public void OnSelectionChanged(IList<ExplorerItem> currentSelection)
    {
        SelectedItems.Clear();
        foreach (var it in currentSelection)
        {
            SelectedItems.Add(it);
        }

        UpdateStatusSummary();
        _ = _inspectorViewModel.UpdateSelectionAsync(SelectedItems.ToList());
    }

    public async Task LoadItemsAsync()
    {
        int generation = Interlocked.Increment(ref _loadGeneration);

        IsLoading = true;
        try
        {
            var items = await _explorerService.GetCurrentItemsAsync();

            // A newer navigation started while this listing was being read: applying it now would
            // show the contents of a folder the user already left.
            if (generation != Volatile.Read(ref _loadGeneration)) return;

            ApplyLoadedItems(items);

            // Refresh inspector with current view
            _ = _inspectorViewModel.UpdateSelectionAsync(Array.Empty<ExplorerItem>());
        }
        finally
        {
            if (generation == Volatile.Read(ref _loadGeneration)) IsLoading = false;
        }
    }

    private void ApplyLoadedItems(IReadOnlyList<ExplorerItem> items)
    {
        var app = System.Windows.Application.Current;
        if (app?.Dispatcher != null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.Invoke(() => SetItemsCollection(items));
            return;
        }

        if (_syncContext != null && SynchronizationContext.Current != _syncContext)
        {
            _syncContext.Send(_ => SetItemsCollection(items), null);
            return;
        }

        SetItemsCollection(items);
    }

    private void SetItemsCollection(IReadOnlyList<ExplorerItem> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
        }

        Breadcrumbs.Clear();
        foreach (var b in _explorerService.GetBreadcrumbs())
        {
            Breadcrumbs.Add(b);
        }

        try
        {
            FilteredItems.Refresh();
        }
        catch
        {
            // Headless / non-dispatcher test fallback
        }

        UpdateStatusSummary();
    }

    private void UpdateNavigationState()
    {
        CanGoBack = _explorerService.CanGoBack;
        CanGoForward = _explorerService.CanGoForward;
        CanGoUp = _explorerService.CanGoUp;
        CurrentPathDisplay = _explorerService.CurrentLocation.DisplayPath;
    }

    private void UpdateStatusSummary()
    {
        if (_showingSearchResults)
        {
            string suffix = IsSearchTruncated ? $" (limit {RecursiveSearchService.DefaultMaxResults} reached)" : string.Empty;
            StatusSummary = $"{SearchResults.Count} match(es) in subfolders{suffix}";
            return;
        }

        int total = Items.Count;
        int selected = SelectedItems.Count;

        if (selected > 0)
        {
            long selBytes = SelectedItems.Where(s => s.Size.HasValue).Sum(s => s.Size!.Value);
            StatusSummary = $"{selected} of {total} item(s) selected ({FormatBytes(selBytes)})";
        }
        else
        {
            long totalBytes = Items.Where(s => s.Size.HasValue).Sum(s => s.Size!.Value);
            StatusSummary = $"{total} item(s) • Total: {FormatBytes(totalBytes)}";
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "0 B";
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1 && counter < suffixes.Length - 1)
        {
            number /= 1024;
            counter++;
        }
        return $"{number:0.##} {suffixes[counter]}";
    }
}
