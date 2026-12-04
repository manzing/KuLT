namespace KLT.App.Views;

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nkx;

public partial class NkrUtilityDialog : Window
{
    private string? _currentNkrPath;
    private string? _stagingDirectory;
    private readonly ObservableCollection<StagedFileItem> _stagedFiles = new();

    public NkrUtilityDialog(string? initialNkrPath = null)
    {
        InitializeComponent();
        GridFiles.ItemsSource = _stagedFiles;
        Closed += (_, _) => CleanupStaging();

        if (!string.IsNullOrWhiteSpace(initialNkrPath) && File.Exists(initialNkrPath))
        {
            _ = LoadNkrAsync(initialNkrPath);
        }
    }

    private void CleanupStaging()
    {
        if (!string.IsNullOrEmpty(_stagingDirectory) && Directory.Exists(_stagingDirectory))
        {
            try
            {
                Directory.Delete(_stagingDirectory, recursive: true);
            }
            catch { }
            _stagingDirectory = null;
        }
    }

    private async void OpenNkr_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Kontakt Resource Container (.nkr)",
            Filter = "Kontakt Resource Containers (*.nkr)|*.nkr|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            await LoadNkrAsync(dlg.FileName);
        }
    }

    private async Task LoadNkrAsync(string nkrPath)
    {
        try
        {
            TxtStatusBadge.Text = "Extracting container…";
            TxtSelectionStatus.Text = $"Unpacking '{Path.GetFileName(nkrPath)}' to staging sandbox…";
            IsEnabled = false;

            CleanupStaging();

            _currentNkrPath = Path.GetFullPath(nkrPath);
            TxtNkrPath.Text = _currentNkrPath;

            _stagingDirectory = Path.Combine(Path.GetTempPath(), $"KLT_Staging_NKR_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_stagingDirectory);

            await Task.Run(async () =>
            {
                using var archive = NkxArchive.Open(_currentNkrPath);
                var options = new ExtractionOptions
                {
                    DestinationDirectory = _stagingDirectory,
                    Overwrite = true
                };
                await archive.ExtractAllAsync(options);
            });

            RefreshExplorer();

            int totalFiles = _stagedFiles.Count;
            long totalBytes = _stagedFiles.Sum(f => f.Size);
            TxtStatusBadge.Text = $"{totalFiles} files ({FormatBytes(totalBytes)})";
            TxtSelectionStatus.Text = $"Extracted {totalFiles} resource items ready for editing.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to open NKR archive:\n{ex.Message}", "NKR Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            TxtStatusBadge.Text = "Load failed";
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private void RefreshExplorer()
    {
        if (string.IsNullOrEmpty(_stagingDirectory) || !Directory.Exists(_stagingDirectory))
            return;

        // Populate tree
        TreeFolders.Items.Clear();
        var rootDir = new DirectoryInfo(_stagingDirectory);

        // Find primary subfolder if any (e.g. "Resources")
        var subDirs = rootDir.GetDirectories();
        if (subDirs.Length == 1)
        {
            var rootItem = CreateFolderTreeNode(subDirs[0]);
            rootItem.IsSelected = true;
            TreeFolders.Items.Add(rootItem);
        }
        else
        {
            var rootItem = CreateFolderTreeNode(rootDir, customLabel: "Resources");
            rootItem.IsSelected = true;
            TreeFolders.Items.Add(rootItem);
        }

        RefreshFileList();
    }

    private TreeViewItem CreateFolderTreeNode(DirectoryInfo dir, string? customLabel = null)
    {
        var node = new TreeViewItem
        {
            Header = customLabel ?? dir.Name,
            Tag = dir.FullName,
            IsExpanded = true
        };

        try
        {
            foreach (var sub in dir.GetDirectories())
            {
                node.Items.Add(CreateFolderTreeNode(sub));
            }
        }
        catch { }

        return node;
    }

    private void TreeFolders_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        RefreshFileList();
    }

    private string GetSelectedFolder()
    {
        if (TreeFolders.SelectedItem is TreeViewItem item && item.Tag is string path && Directory.Exists(path))
        {
            return path;
        }
        return _stagingDirectory ?? string.Empty;
    }

    private void RefreshFileList()
    {
        _stagedFiles.Clear();
        if (string.IsNullOrEmpty(_stagingDirectory) || !Directory.Exists(_stagingDirectory))
            return;

        string targetDir = GetSelectedFolder();
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
            targetDir = _stagingDirectory;

        try
        {
            var dir = new DirectoryInfo(targetDir);
            foreach (var f in dir.GetFiles("*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(_stagingDirectory, f.FullName);
                _stagedFiles.Add(new StagedFileItem
                {
                    Name = f.Name,
                    RelativePath = rel,
                    FullPath = f.FullName,
                    Size = f.Length,
                    Extension = f.Extension.ToUpperInvariant(),
                    Modified = f.LastWriteTime
                });
            }
        }
        catch { }

        TxtFileCount.Text = $"{_stagedFiles.Count} files";
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = GetSelectedFolder();
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
        {
            MessageBox.Show(this, "Please open an NKR container first.", "No Container Open", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = "Select Files to Add to NKR",
            Multiselect = true,
            Filter = "All Supported Files (*.txt;*.ksp;*.png;*.wav;*.ncw)|*.txt;*.ksp;*.png;*.wav;*.ncw|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            int added = 0;
            foreach (var f in dlg.FileNames)
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(f));
                File.Copy(f, dest, overwrite: true);
                added++;
            }
            RefreshFileList();
            TxtSelectionStatus.Text = $"Added {added} file(s) to '{Path.GetFileName(targetDir)}'.";
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = GetSelectedFolder();
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
        {
            MessageBox.Show(this, "Please open an NKR container first.", "No Container Open", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new OpenFolderDialog
        {
            Title = "Select Folder to Add to NKR"
        };

        if (dlg.ShowDialog(this) == true)
        {
            string folderName = Path.GetFileName(dlg.FolderName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            string destDir = Path.Combine(targetDir, folderName);
            CopyDirectory(dlg.FolderName, destDir);

            RefreshExplorer();
            TxtSelectionStatus.Text = $"Added folder '{folderName}' and all contents.";
        }
    }

    private void ReplaceFile_Click(object sender, RoutedEventArgs e)
    {
        if (GridFiles.SelectedItem is not StagedFileItem item)
        {
            MessageBox.Show(this, "Please select a file to replace in the table.", "No File Selected", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = $"Select Replacement for '{item.Name}'",
            Filter = $"Matching Files (*{Path.GetExtension(item.FullPath)})|*{Path.GetExtension(item.FullPath)}|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            File.Copy(dlg.FileName, item.FullPath, overwrite: true);
            RefreshFileList();
            TxtSelectionStatus.Text = $"Replaced '{item.Name}' successfully.";
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = GridFiles.SelectedItems.OfType<StagedFileItem>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Please select one or more files to delete.", "No Files Selected", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(this, $"Are you sure you want to delete {selected.Count} file(s) from the NKR container?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        foreach (var item in selected)
        {
            try
            {
                if (File.Exists(item.FullPath))
                    File.Delete(item.FullPath);
            }
            catch { }
        }

        RefreshFileList();
        TxtSelectionStatus.Text = $"Deleted {selected.Count} file(s).";
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (GridFiles.SelectedItem is StagedFileItem item && File.Exists(item.FullPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not open file:\n{ex.Message}", "Open File Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void GridFiles_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        OpenFile_Click(sender, e);
    }

    private async void SaveNkr_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentNkrPath) || string.IsNullOrEmpty(_stagingDirectory) || !Directory.Exists(_stagingDirectory))
        {
            MessageBox.Show(this, "No NKR container is currently open.", "Cannot Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            BtnSave.IsEnabled = false;
            TxtStatusBadge.Text = "Repacking NKR…";
            TxtSelectionStatus.Text = "Packing modified resources into NKR monolith…";

            // Backup original if requested
            if (ChkCreateBackup.IsChecked == true && File.Exists(_currentNkrPath))
            {
                string backupPath = _currentNkrPath + ".bak";
                if (File.Exists(backupPath))
                {
                    backupPath = Path.Combine(Path.GetDirectoryName(_currentNkrPath) ?? "", $"{Path.GetFileNameWithoutExtension(_currentNkrPath)}_{DateTime.Now:yyyyMMdd_HHmmss}.nkr.bak");
                }
                File.Copy(_currentNkrPath, backupPath, overwrite: true);
            }

            // Pack into a temp file next to the target, then swap it in: a failure mid-pack must
            // not leave a truncated NKR where the library used to be.
            string tempArchivePath = _currentNkrPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await Task.Run(async () =>
                {
                    var packOptions = new NkxArchiveWriter.PackOptions
                    {
                        SourcePathOrFileList = _stagingDirectory,
                        OutputFilePath = tempArchivePath,
                        RootDirectoryName = "Resources",
                        MaxVolumeSize = long.MaxValue
                    };
                    await NkxArchiveWriter.PackAsync(packOptions);
                });

                File.Move(tempArchivePath, _currentNkrPath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempArchivePath)) File.Delete(tempArchivePath);
                }
                catch { }
            }

            TxtStatusBadge.Text = "Saved successfully";
            TxtSelectionStatus.Text = $"NKR container successfully updated: {Path.GetFileName(_currentNkrPath)}";
            MessageBox.Show(this, $"NKR container successfully saved and repacked!\n\nTarget: {_currentNkrPath}", "NKR Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save NKR archive:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            TxtStatusBadge.Text = "Save failed";
        }
        finally
        {
            BtnSave.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] suffixes = ["B", "KB", "MB", "GB", "TB"];
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number /= 1024;
            counter++;
        }
        return $"{number:n1} {suffixes[counter]}";
    }
}

public class StagedFileItem
{
    public string Name { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Extension { get; set; } = string.Empty;
    public DateTime Modified { get; set; }
    public string ModifiedString => Modified.ToString("yyyy-MM-dd HH:mm");
    public string FormattedSize
    {
        get
        {
            if (Size < 1024) return $"{Size} B";
            if (Size < 1024 * 1024) return $"{(Size / 1024.0):F1} KB";
            return $"{(Size / (1024.0 * 1024.0)):F1} MB";
        }
    }
}
