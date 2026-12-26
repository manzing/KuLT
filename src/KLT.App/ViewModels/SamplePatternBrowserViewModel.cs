namespace KLT.App.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KLT.Application.Conversion;

public sealed class SampleCatalogRow : ObservableObject
{
    private bool _isMatchedByPattern;

    public required PauseSampleEntry Entry { get; init; }
    public string RelativePath => Entry.RelativePath;
    public string FileName => Entry.FileName;
    public string FolderPath => Entry.FolderPath;
    public string SourceContainer => Entry.SourceContainer;
    public long SizeBytes => Entry.SizeBytes;
    public string FormattedSize { get; init; } = "—";

    public bool IsMatchedByPattern
    {
        get => _isMatchedByPattern;
        set => SetProperty(ref _isMatchedByPattern, value);
    }
}

public partial class PatternSuggestionItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public required string Pattern { get; init; }
    public required string Category { get; init; }
    public required int MatchCount { get; init; }
    public required long MatchedBytes { get; init; }
    public required double CoveragePercent { get; init; }
    public required string FormattedSize { get; init; }
}

public partial class SamplePatternBrowserViewModel : ObservableObject
{
    private readonly ISampleCatalogSource? _catalogSource;
    private readonly List<PauseSampleEntry> _allEntries = new();
    private readonly List<SampleCatalogRow> _allRows = new();
    private long _totalBytes;
    private bool _syncingPatterns;
    private CancellationTokenSource? _loadCts;

    [ObservableProperty]
    private string _libraryName = string.Empty;

    [ObservableProperty]
    private string _searchFilter = string.Empty;

    [ObservableProperty]
    private bool _showOnlyMatchedSamples;

    [ObservableProperty]
    private string _selectedPatternsText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<SampleCatalogRow> _filteredRows = Array.Empty<SampleCatalogRow>();

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private long _visibleBytes;

    [ObservableProperty]
    private string _visibleSummary = string.Empty;

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private int _matchedCount;

    [ObservableProperty]
    private long _matchedBytes;

    [ObservableProperty]
    private string _matchImpactSummary = string.Empty;

    [ObservableProperty]
    private bool _isAnalyzingSuggestions;

    [ObservableProperty]
    private bool _hasMultipleContainers;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreSamplesCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadAllSamplesCommand))]
    private bool _hasMoreSamples;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreSamplesCommand))]
    [NotifyCanExecuteChangedFor(nameof(LoadAllSamplesCommand))]
    private bool _isLoadingMore;

    [ObservableProperty]
    private int _loadedContainers;

    [ObservableProperty]
    private int _totalContainers;

    [ObservableProperty]
    private int? _totalKnownSamples;

    [ObservableProperty]
    private string _catalogScopeSummary = string.Empty;

    public ObservableCollection<PatternSuggestionItem> SuggestedPatterns { get; } = new();
    public ObservableCollection<string> ActivePatternChips { get; } = new();

    public SamplePatternBrowserViewModel(
        string libraryName,
        IReadOnlyList<PauseSampleEntry> entries,
        string? initialPatterns = null)
    {
        _libraryName = libraryName;
        _selectedPatternsText = SamplePatternHelper.FormatPatterns(SamplePatternHelper.ParsePatterns(initialPatterns));

        if (entries.Count > SampleCatalogService.DefaultMaxSamplesPerBatch)
        {
            _catalogSource = new InMemorySampleCatalogSource(entries);
            var firstSlice = entries.Take(SampleCatalogService.DefaultMaxSamplesPerBatch).ToList();
            // Advance source offset to match initial slice
            _ = _catalogSource.LoadNextBatchAsync(int.MaxValue, SampleCatalogService.DefaultMaxSamplesPerBatch).GetAwaiter().GetResult();
            AppendBatch(new SampleCatalogBatch
            {
                Entries = firstSlice,
                LoadedContainers = _catalogSource.LoadedContainers,
                TotalContainers = _catalogSource.TotalContainers,
                TotalKnownSamples = _catalogSource.TotalKnownSamples,
                HasMore = _catalogSource.HasMore
            });
        }
        else
        {
            int distinctContainers = Math.Max(1, entries
                .Select(e => e.SourceContainer)
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count());

            AppendBatch(new SampleCatalogBatch
            {
                Entries = entries,
                LoadedContainers = entries.Count == 0 ? 0 : distinctContainers,
                TotalContainers = entries.Count == 0 ? 0 : distinctContainers,
                TotalKnownSamples = entries.Count,
                HasMore = false
            });
        }
    }

    public SamplePatternBrowserViewModel(
        string libraryName,
        ISampleCatalogSource catalogSource,
        SampleCatalogBatch initialBatch,
        string? initialPatterns = null)
    {
        _libraryName = libraryName;
        _catalogSource = catalogSource;
        _selectedPatternsText = SamplePatternHelper.FormatPatterns(SamplePatternHelper.ParsePatterns(initialPatterns));

        AppendBatch(initialBatch);
    }

    private bool CanLoadMore() => HasMoreSamples && !IsLoadingMore && _catalogSource != null;

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    public async Task LoadMoreSamplesAsync()
    {
        if (!CanLoadMore()) return;

        IsLoadingMore = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();

        try
        {
            var batch = await _catalogSource!.LoadNextBatchAsync(
                SampleCatalogService.DefaultMaxContainersPerBatch,
                SampleCatalogService.DefaultMaxSamplesPerBatch,
                _loadCts.Token);

            AppendBatch(batch);
            await LoadSuggestionsAsync(_loadCts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    public async Task LoadAllSamplesAsync()
    {
        if (!CanLoadMore()) return;

        IsLoadingMore = true;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();

        try
        {
            var batch = await _catalogSource!.LoadAllAsync(_loadCts.Token);
            AppendBatch(batch);
            await LoadSuggestionsAsync(_loadCts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    public void CancelPendingLoads()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private void AppendBatch(SampleCatalogBatch batch)
    {
        foreach (var entry in batch.Entries)
        {
            _allEntries.Add(entry);
            _totalBytes += entry.SizeBytes;
            _allRows.Add(new SampleCatalogRow
            {
                Entry = entry,
                FormattedSize = SamplePatternHelper.FormatBytes(entry.SizeBytes)
            });
        }

        TotalCount = _allEntries.Count;
        LoadedContainers = batch.LoadedContainers;
        TotalContainers = batch.TotalContainers;
        TotalKnownSamples = batch.TotalKnownSamples;
        HasMoreSamples = batch.HasMore;

        HasMultipleContainers = _allEntries
            .Select(e => e.SourceContainer)
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() > 1;

        UpdateCatalogScopeSummary();
        RefreshPatternMatches();
        ApplyFilter();
    }

    private void UpdateCatalogScopeSummary()
    {
        string samplePart = TotalKnownSamples.HasValue && TotalKnownSamples.Value > TotalCount
            ? $"{TotalCount:N0} / {TotalKnownSamples.Value:N0} samples"
            : HasMoreSamples
                ? $"{TotalCount:N0}+ samples"
                : $"{TotalCount:N0} samples";

        if (TotalContainers > 1)
        {
            CatalogScopeSummary = $"{LoadedContainers}/{TotalContainers} NKX • {samplePart}";
        }
        else
        {
            CatalogScopeSummary = samplePart;
        }
    }

    public async Task LoadSuggestionsAsync(CancellationToken cancellationToken = default)
    {
        if (_allEntries.Count < 2)
            return;

        IsAnalyzingSuggestions = true;
        try
        {
            var snapshot = _allEntries.ToList();
            var suggestions = await Task.Run(
                () => SamplePatternHelper.SuggestPatterns(snapshot, maxSuggestions: 15),
                cancellationToken);

            if (cancellationToken.IsCancellationRequested)
                return;

            var activeSet = SamplePatternHelper.ParsePatterns(SelectedPatternsText)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var existing in SuggestedPatterns)
            {
                existing.PropertyChanged -= OnSuggestionPropertyChanged;
            }
            SuggestedPatterns.Clear();

            foreach (var s in suggestions)
            {
                var item = new PatternSuggestionItem
                {
                    Pattern = s.Pattern,
                    Category = s.Category,
                    MatchCount = s.MatchCount,
                    MatchedBytes = s.MatchedBytes,
                    CoveragePercent = s.CoveragePercent,
                    FormattedSize = SamplePatternHelper.FormatBytes(s.MatchedBytes),
                    IsSelected = activeSet.Contains(s.Pattern)
                };
                item.PropertyChanged += OnSuggestionPropertyChanged;
                SuggestedPatterns.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsAnalyzingSuggestions = false;
        }
    }

    private void OnSuggestionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncingPatterns || e.PropertyName != nameof(PatternSuggestionItem.IsSelected))
            return;

        if (sender is not PatternSuggestionItem item)
            return;

        var current = SamplePatternHelper.ParsePatterns(SelectedPatternsText);
        if (item.IsSelected)
        {
            if (!current.Contains(item.Pattern, StringComparer.OrdinalIgnoreCase))
            {
                current.Add(item.Pattern);
            }
        }
        else
        {
            current.RemoveAll(p => string.Equals(p, item.Pattern, StringComparison.OrdinalIgnoreCase));
        }

        SelectedPatternsText = SamplePatternHelper.FormatPatterns(current);
    }

    partial void OnSearchFilterChanged(string value) => ApplyFilter();

    partial void OnShowOnlyMatchedSamplesChanged(bool value) => ApplyFilter();

    partial void OnSelectedPatternsTextChanged(string value)
    {
        RefreshPatternMatches();
        if (ShowOnlyMatchedSamples)
        {
            ApplyFilter();
        }
    }

    [RelayCommand]
    public void AddFilterAsPattern()
    {
        string normalized = SamplePatternHelper.NormalizeToWildcardPattern(SearchFilter);
        if (string.IsNullOrEmpty(normalized))
            return;

        SelectedPatternsText = SamplePatternHelper.MergePatterns(SelectedPatternsText, [normalized]);
    }

    [RelayCommand]
    public void RemovePatternChip(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return;

        var current = SamplePatternHelper.ParsePatterns(SelectedPatternsText);
        current.RemoveAll(p => string.Equals(p, pattern, StringComparison.OrdinalIgnoreCase));
        SelectedPatternsText = SamplePatternHelper.FormatPatterns(current);
    }

    [RelayCommand]
    public void ClearAllPatterns()
    {
        SelectedPatternsText = string.Empty;
    }

    [RelayCommand]
    public void ClearSearchFilter()
    {
        SearchFilter = string.Empty;
    }

    public void AddPatternsFromSelectedRows(IEnumerable<SampleCatalogRow> rows)
    {
        var names = rows
            .Select(r => r.FileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
            return;

        SelectedPatternsText = SamplePatternHelper.MergePatterns(SelectedPatternsText, names);
    }

    public string GetConfirmedPatternsString() =>
        SamplePatternHelper.FormatPatterns(SamplePatternHelper.ParsePatterns(SelectedPatternsText));

    private void RefreshPatternMatches()
    {
        var patterns = SamplePatternHelper.ParsePatterns(SelectedPatternsText);
        var eval = SamplePatternHelper.EvaluateMatches(_allEntries, patterns);

        foreach (var row in _allRows)
        {
            row.IsMatchedByPattern = eval.MatchedRelativePaths.Contains(row.RelativePath);
        }

        MatchedCount = eval.MatchCount;
        MatchedBytes = eval.MatchedBytes;

        int remaining = Math.Max(0, TotalCount - MatchedCount);
        string matchedSizeStr = MatchedBytes > 0 ? $" ({SamplePatternHelper.FormatBytes(MatchedBytes)})" : string.Empty;
        string pctStr = _totalBytes > 0 && MatchedBytes > 0
            ? $" • {((double)MatchedBytes / _totalBytes) * 100.0:F1}%"
            : string.Empty;

        MatchImpactSummary = MatchedCount == 0
            ? $"0 / {TotalCount:N0} samples selected for exclusion"
            : $"{MatchedCount:N0} / {TotalCount:N0} matched{matchedSizeStr}{pctStr} • {remaining:N0} kept";

        _syncingPatterns = true;
        try
        {
            var activeSet = patterns.ToHashSet(StringComparer.OrdinalIgnoreCase);

            ActivePatternChips.Clear();
            foreach (var p in patterns)
            {
                ActivePatternChips.Add(p);
            }

            foreach (var suggestion in SuggestedPatterns)
            {
                suggestion.IsSelected = activeSet.Contains(suggestion.Pattern);
            }
        }
        finally
        {
            _syncingPatterns = false;
        }
    }

    private void ApplyFilter()
    {
        IEnumerable<SampleCatalogRow> query = _allRows;

        if (ShowOnlyMatchedSamples)
        {
            query = query.Where(r => r.IsMatchedByPattern);
        }

        if (!string.IsNullOrWhiteSpace(SearchFilter))
        {
            var filterPatterns = SearchFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var regexes = PauseContext.CompileRegexes(filterPatterns);
            if (regexes.Count > 0)
            {
                query = query.Where(r => SamplePatternHelper.IsMatch(r.Entry, regexes));
            }
        }

        var list = query.ToList();
        FilteredRows = list;
        VisibleCount = list.Count;
        VisibleBytes = list.Sum(r => r.SizeBytes);

        string sizeSuffix = VisibleBytes > 0 ? $" ({SamplePatternHelper.FormatBytes(VisibleBytes)})" : string.Empty;
        VisibleSummary = $"{VisibleCount:N0} / {TotalCount:N0} shown{sizeSuffix}";
    }
}
