namespace KLT.App.Views;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using KLT.App.ViewModels;
using KLT.Application.Conversion;

public partial class SamplePatternBrowserDialog : Window
{
    private readonly SamplePatternBrowserViewModel _viewModel;
    private readonly CancellationTokenSource _cts = new();

    public string ConfirmedPatterns { get; private set; } = string.Empty;

    public SamplePatternBrowserDialog(
        string libraryName,
        IReadOnlyList<PauseSampleEntry> entries,
        string? initialPatterns = null)
        : this(new SamplePatternBrowserViewModel(libraryName, entries, initialPatterns))
    {
    }

    public SamplePatternBrowserDialog(
        string libraryName,
        ISampleCatalogSource catalogSource,
        SampleCatalogBatch initialBatch,
        string? initialPatterns = null)
        : this(new SamplePatternBrowserViewModel(libraryName, catalogSource, initialBatch, initialPatterns))
    {
    }

    private SamplePatternBrowserDialog(SamplePatternBrowserViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        Loaded += async (_, _) =>
        {
            TxtFilter.Focus();
            await _viewModel.LoadSuggestionsAsync(_cts.Token);
        };

        Closed += (_, _) =>
        {
            _viewModel.CancelPendingLoads();
            _cts.Cancel();
            _cts.Dispose();
        };
    }

    private void AddSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        var selected = GridSamples.SelectedItems.OfType<SampleCatalogRow>().ToList();
        if (selected.Count > 0)
        {
            _viewModel.AddPatternsFromSelectedRows(selected);
        }
    }

    private void GridSamples_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GridSamples.SelectedItem is SampleCatalogRow row)
        {
            string stem = Path.GetFileNameWithoutExtension(row.FileName);
            if (!string.IsNullOrWhiteSpace(stem))
            {
                _viewModel.SearchFilter = stem;
            }
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        ConfirmedPatterns = _viewModel.GetConfirmedPatternsString();
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
