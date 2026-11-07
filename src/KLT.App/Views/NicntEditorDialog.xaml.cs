namespace KLT.App.Views;

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Microsoft.Win32;
using NKXTool.Core;
using NKXTool.Core.Common;
using NKXTool.Core.Containers.Nicnt;

public partial class NicntEditorDialog : Window
{
    private string? _currentNicntPath;
    private string? _stagingDirectory;
    private string? _stagedXmlPath;
    private bool _isMonolith;
    private string _version = "1.0.0";
    private readonly ObservableCollection<StagedFileItem> _stagedFiles = new();

    public NicntEditorDialog(string? initialNicntPath = null)
    {
        InitializeComponent();
        GridFiles.ItemsSource = _stagedFiles;
        Closed += (_, _) => CleanupStaging();

        if (!string.IsNullOrWhiteSpace(initialNicntPath) && File.Exists(initialNicntPath))
        {
            _ = LoadNicntAsync(initialNicntPath);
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

    private async void OpenNicnt_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Kontakt NICNT File (.nicnt)",
            Filter = "Kontakt NICNT Files (*.nicnt)|*.nicnt|XML Files (*.xml)|*.xml|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            await LoadNicntAsync(dlg.FileName);
        }
    }

    private async Task LoadNicntAsync(string nicntPath)
    {
        try
        {
            TxtStatusBadge.Text = "Loading NICNT…";
            TxtSelectionStatus.Text = $"Parsing '{Path.GetFileName(nicntPath)}'…";
            IsEnabled = false;

            CleanupStaging();

            _currentNicntPath = Path.GetFullPath(nicntPath);
            TxtNicntPath.Text = _currentNicntPath;

            _stagingDirectory = Path.Combine(Path.GetTempPath(), $"KLT_Staging_NICNT_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_stagingDirectory);

            byte[] headerProbe = new byte[32];
            using (var fs = File.OpenRead(_currentNicntPath))
            {
                int read = fs.Read(headerProbe, 0, 32);
            }

            string magicStr = Encoding.ASCII.GetString(headerProbe);
            _isMonolith = magicStr.StartsWith("/\\ NI FC MTD");

            if (_isMonolith)
            {
                await Task.Run(async () =>
                {
                    using var archive = NkxArchive.Open(_currentNicntPath);
                    var options = new ExtractionOptions
                    {
                        DestinationDirectory = _stagingDirectory,
                        Overwrite = true
                    };
                    await archive.ExtractAllAsync(options);
                });

                // Find extracted XML file
                var xmlFiles = Directory.GetFiles(_stagingDirectory, "*.xml", SearchOption.TopDirectoryOnly);
                if (xmlFiles.Length > 0)
                {
                    _stagedXmlPath = xmlFiles[0];
                }
                else
                {
                    _stagedXmlPath = Path.Combine(_stagingDirectory, $"{Path.GetFileNameWithoutExtension(_currentNicntPath)}.xml");
                }

                // Check version
                string verPath = Path.Combine(_stagingDirectory, "ContentVersion.txt");
                if (File.Exists(verPath))
                {
                    try { _version = File.ReadAllText(verPath).Trim(); } catch { }
                }

                TxtStatusBadge.Text = "Monolith Container";
            }
            else
            {
                // Pure XML .nicnt
                _stagedXmlPath = Path.Combine(_stagingDirectory, Path.GetFileName(_currentNicntPath));
                File.Copy(_currentNicntPath, _stagedXmlPath, overwrite: true);

                // If wallpaper or other resources are next to it, stage them too
                string? parentDir = Path.GetDirectoryName(_currentNicntPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    string wp = Path.Combine(parentDir, "wallpaper.png");
                    if (File.Exists(wp))
                    {
                        string resDir = Path.Combine(_stagingDirectory, "Resources");
                        Directory.CreateDirectory(resDir);
                        File.Copy(wp, Path.Combine(resDir, "wallpaper.png"), overwrite: true);
                    }
                }

                TxtStatusBadge.Text = "ProductHints XML";
            }

            // Load XML into editor
            if (File.Exists(_stagedXmlPath))
            {
                TxtXmlEditor.Text = File.ReadAllText(_stagedXmlPath);
                TxtXmlFileName.Text = Path.GetFileName(_stagedXmlPath);
            }

            RefreshExplorer();
            TxtSelectionStatus.Text = $"Loaded '{Path.GetFileName(_currentNicntPath)}' ({(_isMonolith ? "monolith" : "XML")}) ready for editing.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to open NICNT file:\n{ex.Message}", "NICNT Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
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

        TreeFolders.Items.Clear();
        var rootDir = new DirectoryInfo(_stagingDirectory);

        var rootItem = CreateFolderTreeNode(rootDir, customLabel: Path.GetFileNameWithoutExtension(_currentNicntPath) ?? "Root");
        rootItem.IsSelected = true;
        TreeFolders.Items.Add(rootItem);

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

    private void TxtXmlEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        string text = TxtXmlEditor.Text;
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(text);
            TxtXmlValidation.Text = "Valid XML structure";
            TxtXmlValidation.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
        }
        catch (Exception ex)
        {
            TxtXmlValidation.Text = $"XML Syntax: {ex.Message}";
            TxtXmlValidation.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(244, 67, 54));
        }
    }

    private void ReloadXml_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_stagedXmlPath) && File.Exists(_stagedXmlPath))
        {
            TxtXmlEditor.Text = File.ReadAllText(_stagedXmlPath);
            TxtSelectionStatus.Text = "Reloaded XML from disk.";
        }
    }

    private void OpenXmlExternal_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_stagedXmlPath) && File.Exists(_stagedXmlPath))
        {
            try
            {
                // Save current text first
                File.WriteAllText(_stagedXmlPath, TxtXmlEditor.Text, Encoding.UTF8);
                Process.Start(new ProcessStartInfo(_stagedXmlPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not open external editor:\n{ex.Message}", "External Editor Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = GetSelectedFolder();
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
        {
            MessageBox.Show(this, "Please open a NICNT file first.", "No Container Open", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = "Select Files to Add to NICNT",
            Multiselect = true,
            Filter = "Images & XML (*.png;*.jpg;*.xml)|*.png;*.jpg;*.xml|All Files (*.*)|*.*"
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
            MessageBox.Show(this, "Please open a NICNT file first.", "No Container Open", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new OpenFolderDialog
        {
            Title = "Select Folder to Add to NICNT"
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
            if (!string.IsNullOrEmpty(_stagedXmlPath) && string.Equals(item.FullPath, _stagedXmlPath, StringComparison.OrdinalIgnoreCase))
            {
                TxtXmlEditor.Text = File.ReadAllText(_stagedXmlPath);
            }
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

        var confirm = MessageBox.Show(this, $"Are you sure you want to delete {selected.Count} file(s)?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question);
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

    private async void SaveNicnt_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentNicntPath) || string.IsNullOrEmpty(_stagingDirectory) || !Directory.Exists(_stagingDirectory))
        {
            MessageBox.Show(this, "No NICNT file is currently open.", "Cannot Save", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            BtnSave.IsEnabled = false;
            TxtStatusBadge.Text = "Saving NICNT…";
            TxtSelectionStatus.Text = "Validating and saving NICNT file…";

            string xmlContent = TxtXmlEditor.Text;

            // Validate XML before saving
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(xmlContent);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"The ProductHints XML is not valid XML:\n{ex.Message}", "XML Syntax Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // Write modified XML to staged file
            if (!string.IsNullOrEmpty(_stagedXmlPath))
            {
                File.WriteAllText(_stagedXmlPath, xmlContent, Encoding.UTF8);
            }

            // Create backup if requested
            if (ChkCreateBackup.IsChecked == true && File.Exists(_currentNicntPath))
            {
                string backupPath = _currentNicntPath + ".bak";
                if (File.Exists(backupPath))
                {
                    backupPath = Path.Combine(Path.GetDirectoryName(_currentNicntPath) ?? "", $"{Path.GetFileNameWithoutExtension(_currentNicntPath)}_{DateTime.Now:yyyyMMdd_HHmmss}.nicnt.bak");
                }
                File.Copy(_currentNicntPath, backupPath, overwrite: true);
            }

            string? resDir = Path.Combine(_stagingDirectory, "Resources");
            bool hasResources = Directory.Exists(resDir) && Directory.GetFiles(resDir, "*", SearchOption.AllDirectories).Length > 0;

            if (_isMonolith || hasResources)
            {
                await Task.Run(async () =>
                {
                    await NicntArchiveWriter.PackAsync(
                        _currentNicntPath,
                        xmlContent,
                        _version,
                        hasResources ? resDir : null);
                });
            }
            else
            {
                // Pure XML file
                File.WriteAllText(_currentNicntPath, xmlContent, Encoding.UTF8);
            }

            TxtStatusBadge.Text = "Saved successfully";
            TxtSelectionStatus.Text = $"NICNT file successfully updated: {Path.GetFileName(_currentNicntPath)}";
            MessageBox.Show(this, $"NICNT file successfully saved and updated!\n\nTarget: {_currentNicntPath}", "NICNT Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save NICNT:\n{ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
}
