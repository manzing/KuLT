namespace KLT.App.Views;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using KLT.Application.Audio;
using Microsoft.Win32;

public partial class ExportAudioDialog : Window
{
    public string SourcePath { get; private set; } = string.Empty;
    public IReadOnlyList<string> SourcePaths { get; private set; } = [];
    public string DestinationDirectory { get; private set; } = string.Empty;
    public AudioExportFormat TargetFormat { get; private set; } = AudioExportFormat.Wav24;
    public int DitherProfile { get; private set; } = 6;
    public bool Recursive { get; private set; } = true;
    public bool Overwrite { get; private set; } = true;

    public ExportAudioDialog(string? initialSource = null, string? initialDestination = null)
        : this(string.IsNullOrWhiteSpace(initialSource) ? null : [initialSource], initialDestination)
    {
    }

    public ExportAudioDialog(IEnumerable<string>? initialSources, string? initialDestination = null)
    {
        InitializeComponent();
        InitDitherProfiles();

        var sources = initialSources?
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

        if (sources.Count > 0)
        {
            TxtSource.Text = string.Join("; ", sources);
            UpdateSourceSummary(sources);

            string first = sources[0];
            if (File.Exists(first))
            {
                initialDestination ??= Path.GetDirectoryName(first);
            }
            else if (Directory.Exists(first))
            {
                initialDestination ??= first;
            }
        }

        TxtDestination.Text = initialDestination ?? "";
    }

    private void UpdateSourceSummary(IReadOnlyList<string> sources)
    {
        if (sources.Count > 1)
        {
            TxtSourceSummary.Text = $"{sources.Count} source item(s) selected";
            TxtSourceSummary.Visibility = Visibility.Visible;
        }
        else
        {
            TxtSourceSummary.Text = string.Empty;
            TxtSourceSummary.Visibility = Visibility.Collapsed;
        }
    }

    private static List<string> ParseSourcePaths(string rawText)
    {
        string trimmed = rawText.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return [];

        if (File.Exists(trimmed) || Directory.Exists(trimmed))
            return [trimmed];

        return trimmed
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('"'))
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void InitDitherProfiles()
    {
        CmbDitherProfile.ItemsSource = ReSamplerProfile.AllProfiles;
        CmbDitherProfile.SelectedValue = 6;
    }

    private void CmbTargetFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PnlDitherProfile == null) return;
        PnlDitherProfile.Visibility = (CmbTargetFormat.SelectedIndex == 1)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void BrowseSourceFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Source Audio File(s) (.ncw or .wav)",
            Filter = "Audio Files (*.ncw;*.wav)|*.ncw;*.wav|NCW Monolith Samples (*.ncw)|*.ncw|WAV Audio (*.wav)|*.wav|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dialog.ShowDialog() == true && dialog.FileNames.Length > 0)
        {
            var selected = dialog.FileNames
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            TxtSource.Text = string.Join("; ", selected);
            UpdateSourceSummary(selected);

            if (string.IsNullOrWhiteSpace(TxtDestination.Text))
            {
                TxtDestination.Text = Path.GetDirectoryName(selected[0]) ?? "";
            }
        }
    }

    private void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Folder Containing Audio Files"
        };

        if (dialog.ShowDialog() == true)
        {
            TxtSource.Text = dialog.FolderName;
            UpdateSourceSummary([dialog.FolderName]);
            if (string.IsNullOrWhiteSpace(TxtDestination.Text))
            {
                TxtDestination.Text = dialog.FolderName;
            }
        }
    }

    private void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Destination Folder for Converted Audio"
        };

        if (!string.IsNullOrEmpty(TxtDestination.Text) && Directory.Exists(TxtDestination.Text))
        {
            dialog.InitialDirectory = TxtDestination.Text;
        }

        if (dialog.ShowDialog() == true)
        {
            TxtDestination.Text = dialog.FolderName;
        }
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        var sources = ParseSourcePaths(TxtSource.Text);
        string dest = TxtDestination.Text.Trim();

        if (sources.Count == 0 || sources.Any(s => !File.Exists(s) && !Directory.Exists(s)))
        {
            MessageBox.Show(this, "Please specify one or more valid source audio files or a directory.", "Source Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(dest))
        {
            MessageBox.Show(this, "Please choose a destination directory.", "Destination Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SourcePaths = sources;
        SourcePath = sources[0];
        DestinationDirectory = dest;

        TargetFormat = CmbTargetFormat.SelectedIndex switch
        {
            0 => AudioExportFormat.Wav24,
            1 => AudioExportFormat.Wav16,
            2 => AudioExportFormat.Flac,
            3 => AudioExportFormat.Ncw,
            _ => AudioExportFormat.Wav24
        };

        int dither = 6;
        if (CmbDitherProfile.SelectedItem is ReSamplerProfile prof)
        {
            dither = prof.Id;
        }
        else if (CmbDitherProfile.SelectedValue is int val)
        {
            dither = val;
        }
        DitherProfile = dither;
        Recursive = ChkRecursive.IsChecked == true;
        Overwrite = ChkOverwrite.IsChecked == true;

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
