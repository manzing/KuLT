namespace KLT.App.Views;

using System;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using NKXTool.Core.Containers.Nkx;

public partial class RepackNkxDialog : Window
{
    public string SourceFolder => TxtSource.Text.Trim();
    public string DestinationFile => TxtDestination.Text.Trim();
    public string RootDirName => string.IsNullOrWhiteSpace(TxtRootDirName.Text) ? "Samples" : TxtRootDirName.Text.Trim();
    public long MaxVolumeSize { get; private set; } = long.MaxValue;

    public RepackNkxDialog(string? initialSourceFolder = null)
    {
        InitializeComponent();

        if (!string.IsNullOrEmpty(initialSourceFolder) && Directory.Exists(initialSourceFolder))
        {
            TxtSource.Text = initialSourceFolder;
            SuggestDestination(initialSourceFolder);
        }
    }

    private void SuggestDestination(string sourceDir)
    {
        try
        {
            string folderName = Path.GetFileName(sourceDir.TrimEnd('\\', '/'));
            string? parent = Path.GetDirectoryName(sourceDir.TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(parent))
            {
                TxtDestination.Text = Path.Combine(parent, folderName + ".nkx");
            }
        }
        catch { }
    }

    private void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Directory of Samples to Pack into NKX"
        };
        if (!string.IsNullOrEmpty(TxtSource.Text) && Directory.Exists(TxtSource.Text))
        {
            dialog.InitialDirectory = TxtSource.Text;
        }

        if (dialog.ShowDialog() == true)
        {
            TxtSource.Text = dialog.FolderName;
            SuggestDestination(dialog.FolderName);
        }
    }

    private void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save Monolith Archive As",
            Filter = "Kontakt Monolith (*.nkx)|*.nkx|All Files (*.*)|*.*",
            DefaultExt = ".nkx"
        };
        if (!string.IsNullOrEmpty(TxtDestination.Text))
        {
            string? dir = Path.GetDirectoryName(TxtDestination.Text);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                dialog.InitialDirectory = dir;
            }
            dialog.FileName = Path.GetFileName(TxtDestination.Text);
        }

        if (dialog.ShowDialog() == true)
        {
            TxtDestination.Text = dialog.FileName;
        }
    }

    private void TxtSource_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        string path = TxtSource.Text.Trim();
        if (Directory.Exists(path))
        {
            try
            {
                var files = Directory.GetFiles(path, "*.*", SearchOption.AllDirectories);
                long totalBytes = files.Sum(f => new FileInfo(f).Length);
                double mb = totalBytes / (1024.0 * 1024.0);
                TxtSourceStats.Text = $"{files.Length} file(s) found in directory (~{mb:F1} MB).";
            }
            catch
            {
                TxtSourceStats.Text = "Directory selected.";
            }
        }
        else
        {
            TxtSourceStats.Text = "Directory does not exist.";
        }
    }

    private void Pack_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SourceFolder) || !Directory.Exists(SourceFolder))
        {
            TxtValidation.Text = "Please select a valid source directory.";
            return;
        }

        if (string.IsNullOrWhiteSpace(DestinationFile))
        {
            TxtValidation.Text = "Please specify an output .nkx file destination.";
            return;
        }

        // Check strict single volume limit if chosen
        if (CmbVolumeSize.SelectedIndex == 1)
        {
            try
            {
                var files = Directory.GetFiles(SourceFolder, "*.*", SearchOption.AllDirectories);
                long totalBytes = files.Sum(f => new FileInfo(f).Length);
                if (totalBytes > NkxArchiveWriter.DefaultMaxVolumeBytes)
                {
                    double gb = totalBytes / (1024.0 * 1024.0 * 1024.0);
                    TxtValidation.Text = $"Source size ({gb:F2} GB) exceeds standard 1.95 GB limit. Use Auto-Split.";
                    return;
                }
            }
            catch { }
        }

        // Standard Kontakt container boundary: ~1.95 GB (2,090,000,000 bytes)
        MaxVolumeSize = NkxArchiveWriter.DefaultMaxVolumeBytes;

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
