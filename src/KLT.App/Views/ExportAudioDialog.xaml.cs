namespace KLT.App.Views;

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using KLT.Application.Audio;
using Microsoft.Win32;

public partial class ExportAudioDialog : Window
{
    public string SourcePath { get; private set; } = string.Empty;
    public string DestinationDirectory { get; private set; } = string.Empty;
    public AudioExportFormat TargetFormat { get; private set; } = AudioExportFormat.Wav24;
    public int DitherProfile { get; private set; } = 6;
    public bool Recursive { get; private set; } = true;
    public bool Overwrite { get; private set; } = true;

    public ExportAudioDialog(string? initialSource = null, string? initialDestination = null)
    {
        InitializeComponent();
        InitDitherProfiles();

        if (!string.IsNullOrWhiteSpace(initialSource))
        {
            TxtSource.Text = initialSource;
            if (File.Exists(initialSource))
            {
                initialDestination ??= Path.GetDirectoryName(initialSource);
            }
            else if (Directory.Exists(initialSource))
            {
                initialDestination ??= initialSource;
            }
        }

        TxtDestination.Text = initialDestination ?? "";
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
            Title = "Select Source Audio File (.ncw or .wav)",
            Filter = "Audio Files (*.ncw;*.wav)|*.ncw;*.wav|NCW Monolith Samples (*.ncw)|*.ncw|WAV Audio (*.wav)|*.wav|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            TxtSource.Text = dialog.FileName;
            if (string.IsNullOrWhiteSpace(TxtDestination.Text))
            {
                TxtDestination.Text = Path.GetDirectoryName(dialog.FileName) ?? "";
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
        string src = TxtSource.Text.Trim();
        string dest = TxtDestination.Text.Trim();

        if (string.IsNullOrWhiteSpace(src) || (!File.Exists(src) && !Directory.Exists(src)))
        {
            MessageBox.Show(this, "Please specify a valid source audio file or directory.", "Source Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(dest))
        {
            MessageBox.Show(this, "Please choose a destination directory.", "Destination Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SourcePath = src;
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
