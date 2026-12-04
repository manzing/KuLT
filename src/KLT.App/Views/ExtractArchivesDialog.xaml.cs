namespace KLT.App.Views;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using KLT.Application.Audio;
using KLT.Application.Extraction;
using Microsoft.Win32;

public partial class ExtractArchivesDialog : Window
{
    private List<string> _candidateArchives = new();
    private string _sourceDiskFolder = string.Empty;
    private bool _isFolderMode;

    public ArchiveExtractionOptions Options { get; private set; } = new();
    public List<string> FinalArchiveList { get; private set; } = new();

    public ExtractArchivesDialog(List<string> archivePaths, string? suggestedDestination = null)
    {
        InitializeComponent();
        InitDitherProfiles();

        _candidateArchives = archivePaths;
        _isFolderMode = false;
        ChkIncludeSubfolders.Visibility = Visibility.Collapsed;

        if (archivePaths.Count == 1)
        {
            TxtSource.Text = archivePaths[0];
            TxtSourceSummary.Text = $"1 archive targeted: {Path.GetFileName(archivePaths[0])}";
            suggestedDestination ??= Path.GetDirectoryName(archivePaths[0]) ?? "";
        }
        else if (archivePaths.Count > 1)
        {
            TxtSource.Text = string.Join("; ", archivePaths);
            TxtSourceSummary.Text = $"{archivePaths.Count} archives targeted.";
            suggestedDestination ??= Path.GetDirectoryName(archivePaths[0]) ?? "";
        }

        TxtDestination.Text = suggestedDestination ?? "";
        UpdateAudioFormatSectionVisibility();
    }

    public ExtractArchivesDialog(string folderPath, string? suggestedDestination = null)
    {
        InitializeComponent();
        InitDitherProfiles();

        _sourceDiskFolder = folderPath;
        _isFolderMode = true;
        ChkIncludeSubfolders.Visibility = Visibility.Visible;

        TxtSource.Text = folderPath;
        TxtSourceSummary.Text = $"Scanning folder: {folderPath}";
        TxtDestination.Text = suggestedDestination ?? folderPath;
        UpdateAudioFormatSectionVisibility();
    }

    private void InitDitherProfiles()
    {
        CmbDitherProfile.ItemsSource = ReSamplerProfile.AllProfiles;
        CmbDitherProfile.SelectedValue = 6;
    }

    private void CmbAudioFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PnlDitherProfile == null) return;
        PnlDitherProfile.Visibility = (CmbAudioFormat.SelectedIndex == 2)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateAudioFormatSectionVisibility()
    {
        if (CardAudioFormat == null || CmbAudioFormat == null) return;

        // In folder mode, archives can be anything (NKX monolithes, etc.), so keep audio format selection visible.
        if (_isFolderMode)
        {
            CardAudioFormat.Visibility = Visibility.Visible;
            return;
        }

        // Check the candidates or current single file
        var archivesToCheck = new List<string>();
        if (_candidateArchives.Count > 0)
        {
            archivesToCheck.AddRange(_candidateArchives);
        }
        else if (!string.IsNullOrWhiteSpace(TxtSource.Text))
        {
            archivesToCheck.AddRange(TxtSource.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        if (archivesToCheck.Count == 0)
        {
            CardAudioFormat.Visibility = Visibility.Visible;
            return;
        }

        // If all candidate files are non-audio archives (.nicnt, .nkr), hide audio format conversion options
        bool hasAudioArchive = archivesToCheck.Any(p =>
        {
            var ext = Path.GetExtension(p).ToLowerInvariant();
            return ext == ".nkx" || ext == ".nks";
        });

        if (!hasAudioArchive && archivesToCheck.All(p =>
        {
            var ext = Path.GetExtension(p).ToLowerInvariant();
            return ext == ".nicnt" || ext == ".nkr";
        }))
        {
            CardAudioFormat.Visibility = Visibility.Collapsed;
            CmbAudioFormat.SelectedIndex = 0; // Force Original
        }
        else
        {
            CardAudioFormat.Visibility = Visibility.Visible;
        }
    }

    private void TxtSource_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TxtSourceSummary == null) return;
        string src = TxtSource.Text.Trim();

        if (File.Exists(src))
        {
            _isFolderMode = false;
            _candidateArchives = [src];
            ChkIncludeSubfolders.Visibility = Visibility.Collapsed;
            TxtSourceSummary.Text = $"Target archive: {Path.GetFileName(src)}";
            if (string.IsNullOrWhiteSpace(TxtDestination.Text))
            {
                TxtDestination.Text = Path.GetDirectoryName(src) ?? "";
            }
        }
        else if (Directory.Exists(src))
        {
            _isFolderMode = true;
            _sourceDiskFolder = src;
            ChkIncludeSubfolders.Visibility = Visibility.Visible;
            TxtSourceSummary.Text = $"Scanning directory: {src}";
            if (string.IsNullOrWhiteSpace(TxtDestination.Text))
            {
                TxtDestination.Text = src;
            }
        }
        else if (!string.IsNullOrWhiteSpace(src) && src.Contains(';'))
        {
            _isFolderMode = false;
            var files = src.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _candidateArchives = [.. files];
            ChkIncludeSubfolders.Visibility = Visibility.Collapsed;
            TxtSourceSummary.Text = $"{_candidateArchives.Count} archives selected.";
        }
        else
        {
            TxtSourceSummary.Text = "Please select a valid archive file (.nkx, .nkr, .nicnt, .nks) or folder.";
        }

        UpdateAudioFormatSectionVisibility();
    }

    private void BrowseSourceArchive_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Kontakt Archive",
            Filter = "Kontakt Containers (*.nkx;*.nkr;*.nicnt;*.nks)|*.nkx;*.nkr;*.nicnt;*.nks|NKX Audio Monolith (*.nkx)|*.nkx|NKR Resources (*.nkr)|*.nkr|NICNT Monolith Header (*.nicnt)|*.nicnt|Legacy NKS (*.nks)|*.nks|All Files (*.*)|*.*",
            Multiselect = true
        };

        if (dialog.ShowDialog() == true)
        {
            if (dialog.FileNames.Length == 1)
            {
                TxtSource.Text = dialog.FileName;
            }
            else
            {
                TxtSource.Text = string.Join("; ", dialog.FileNames);
            }
        }
    }

    private void BrowseSourceFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Folder Containing Kontakt Archives"
        };

        if (dialog.ShowDialog() == true)
        {
            TxtSource.Text = dialog.FolderName;
        }
    }

    private void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Destination Folder for Extraction"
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

        if (string.IsNullOrWhiteSpace(src))
        {
            MessageBox.Show(this, "Please choose a source archive or directory.", "Source Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(dest))
        {
            MessageBox.Show(this, "Please choose a destination directory.", "Destination Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var collision = CmbCollision.SelectedIndex switch
        {
            1 => CollisionPolicy.Skip,
            2 => CollisionPolicy.Rename,
            _ => CollisionPolicy.Overwrite
        };

        // Overwrite stays the default, as before, but it must never replace files silently.
        if (collision == CollisionPolicy.Overwrite && DestinationHasEntries(dest))
        {
            var answer = MessageBox.Show(
                this,
                $"The destination folder already contains files:\n{dest}\n\n" +
                "Files with the same relative path will be replaced. This cannot be undone.\n\n" +
                "Continue with overwrite?",
                "Overwrite existing files?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes) return;
        }

        var audioFormat = CmbAudioFormat.SelectedIndex switch
        {
            1 => AudioExportFormat.Wav24,
            2 => AudioExportFormat.Wav16,
            3 => AudioExportFormat.Flac,
            _ => AudioExportFormat.Original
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

        Options = new ArchiveExtractionOptions
        {
            DestinationFolder = dest,
            ExtractEachArchiveToOwnFolder = ChkOwnFolder.IsChecked == true,
            IncludeSubfoldersOnDisk = ChkIncludeSubfolders.IsChecked == true,
            CollisionPolicy = collision,
            AudioFormat = audioFormat,
            DitherProfile = dither
        };

        var extractionService = new ExtractionService();
        if (_isFolderMode || Directory.Exists(src))
        {
            FinalArchiveList = extractionService.DiscoverArchives(src, Options.IncludeSubfoldersOnDisk);
            if (FinalArchiveList.Count == 0)
            {
                MessageBox.Show(this, "No supported archives (.nkx, .nkr, .nicnt, .nks) found in the selected folder.", "No Archives Found", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
        }
        else
        {
            if (_candidateArchives.Count > 0)
            {
                FinalArchiveList = _candidateArchives.Where(File.Exists).ToList();
            }
            else if (File.Exists(src))
            {
                FinalArchiveList = [src];
            }
        }

        if (FinalArchiveList.Count == 0)
        {
            MessageBox.Show(this, "No valid archives found to extract.", "Nothing to Extract", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
        Close();
    }

    private static bool DestinationHasEntries(string directory)
    {
        try
        {
            return Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any();
        }
        catch
        {
            return false;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
