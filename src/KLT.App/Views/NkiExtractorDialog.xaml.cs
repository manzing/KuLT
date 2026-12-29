using System.IO;
using System.Windows;
using System.Windows.Controls;
using KLT.Application.Extraction;
using KLT.Application.Nki;
using KLT.Application.Nki.Preview;
using Microsoft.Win32;

namespace KLT.App.Views;

public partial class NkiExtractorDialog : Window
{
    private readonly List<string> _instruments = [];
    private bool _updatingDestination;

    public IReadOnlyList<string> SelectedInstruments => _instruments;
    public NkiExportOptions Options { get; private set; } = new();

    public NkiExtractorDialog(IEnumerable<string>? initialNkiPaths = null, string? suggestedDestination = null)
    {
        InitializeComponent();

        if (initialNkiPaths != null)
        {
            foreach (var p in initialNkiPaths)
            {
                AddInstrumentPath(p);
            }
        }

        if (!string.IsNullOrWhiteSpace(suggestedDestination))
        {
            TxtDestination.Text = suggestedDestination;
        }

        RefreshInstrumentList();
        SyncDestinationSubfolder();
    }

    private void AddInstrumentPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = Path.GetFullPath(path);
        string ext = Path.GetExtension(full);
        if (!ext.Equals(".nki", StringComparison.OrdinalIgnoreCase) &&
            !ext.Equals(".nkm", StringComparison.OrdinalIgnoreCase))
            return;

        if (!_instruments.Contains(full, StringComparer.OrdinalIgnoreCase))
        {
            _instruments.Add(full);
        }
    }

    private void RefreshInstrumentList()
    {
        LstInstruments.Items.Clear();
        foreach (var path in _instruments)
        {
            LstInstruments.Items.Add(path);
        }
        TxtInstrumentCount.Text = $"{_instruments.Count} instrument(s)";
        if (IsLoaded)
            SyncDestinationSubfolder();
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Filter = "Kontakt Instruments (*.nki;*.nkm)|*.nki;*.nkm|All Files (*.*)|*.*",
            Title = "Select Kontakt Instruments"
        };

        if (dlg.ShowDialog(this) == true)
        {
            foreach (var f in dlg.FileNames)
                AddInstrumentPath(f);
            RefreshInstrumentList();
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select folder containing .nki instruments"
        };

        if (dlg.ShowDialog(this) == true && Directory.Exists(dlg.FolderName))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.AllDirectories))
                {
                    AddInstrumentPath(f);
                }
            }
            catch (Exception ex)
            {
                TxtValidation.Text = ex.Message;
            }
            RefreshInstrumentList();
        }
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var toRemove = LstInstruments.SelectedItems.Cast<string>().ToList();
        foreach (var item in toRemove)
        {
            _instruments.RemoveAll(p => string.Equals(p, item, StringComparison.OrdinalIgnoreCase));
        }
        RefreshInstrumentList();
    }

    private void BrowseDestination_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select Export Destination Folder"
        };

        if (!string.IsNullOrWhiteSpace(TxtDestination.Text) && Directory.Exists(TxtDestination.Text))
            dlg.InitialDirectory = TxtDestination.Text;

        if (dlg.ShowDialog(this) == true)
        {
            SetDestinationText(dlg.FolderName);
            SyncDestinationSubfolder();
        }
    }

    private void ChkCreateSubfolder_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        SyncDestinationSubfolder();
    }

    private void TxtDestination_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingDestination) return;
    }

    private string? GetDetectedLibraryFolderName()
    {
        if (_instruments.Count == 0)
            return null;

        try
        {
            using var resolver = new NkiSampleResolver(_instruments[0], null, new NkiKeyProvider());
            string root = resolver.LibraryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(root);
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    private void SyncDestinationSubfolder()
    {
        string current = TxtDestination.Text.Trim();
        if (string.IsNullOrWhiteSpace(current))
            return;

        string? libName = GetDetectedLibraryFolderName();
        if (string.IsNullOrWhiteSpace(libName))
            return;

        string trimmed = current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string tail = Path.GetFileName(trimmed);
        bool hasSubfolder = string.Equals(tail, libName, StringComparison.OrdinalIgnoreCase);

        if (ChkCreateSubfolder.IsChecked == true && !hasSubfolder)
        {
            SetDestinationText(Path.Combine(trimmed, libName));
        }
        else if (ChkCreateSubfolder.IsChecked != true && hasSubfolder)
        {
            string? parent = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrWhiteSpace(parent))
                SetDestinationText(parent);
        }
    }

    private void SetDestinationText(string value)
    {
        _updatingDestination = true;
        try
        {
            TxtDestination.Text = value;
            TxtDestination.CaretIndex = value.Length;
        }
        finally
        {
            _updatingDestination = false;
        }
    }

    private void WarningOption_Changed(object sender, RoutedEventArgs e)
    {
        if (BannerNkxWarning == null || GridNkxName == null || BannerNcwWarning == null)
            return;

        bool packNkx = ChkPackNkx.IsChecked == true;
        GridNkxName.Visibility = packNkx ? Visibility.Visible : Visibility.Collapsed;
        BannerNkxWarning.Visibility = packNkx ? Visibility.Visible : Visibility.Collapsed;
        BannerNcwWarning.Visibility = ChkCompressNcw.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        TxtValidation.Text = string.Empty;

        if (_instruments.Count == 0)
        {
            TxtValidation.Text = "Please add at least one .nki or .nkm instrument.";
            return;
        }

        string dest = TxtDestination.Text.Trim();
        if (string.IsNullOrWhiteSpace(dest))
        {
            TxtValidation.Text = "Please choose a destination folder.";
            return;
        }

        CollisionPolicy policy = CmbCollision.SelectedIndex switch
        {
            1 => CollisionPolicy.Skip,
            2 => CollisionPolicy.Rename,
            _ => CollisionPolicy.Overwrite
        };

        Options = new NkiExportOptions
        {
            DestinationFolder = dest,
            CreateLibrarySubfolder = ChkCreateSubfolder.IsChecked == true,
            PreserveDirectoryTree = ChkPreserveTree.IsChecked == true,
            IncludeNkrFiles = ChkIncludeNkr.IsChecked == true,
            IncludeNicntFiles = ChkIncludeNicnt.IsChecked == true,
            PackSamplesIntoDedicatedNkx = ChkPackNkx.IsChecked == true,
            DedicatedNkxFileName = string.IsNullOrWhiteSpace(TxtNkxName.Text) ? "Samples.nkx" : TxtNkxName.Text.Trim(),
            CompressWavToNcw = ChkCompressNcw.IsChecked == true,
            CollisionPolicy = policy
        };

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
