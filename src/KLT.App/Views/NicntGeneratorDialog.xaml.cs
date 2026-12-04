namespace KLT.App.Views;

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using KLT.Application.Nicnt;
using KLT.Application.Nki;
using KLT.App.Localization;
using NKXTool.Core.Containers.Nicnt;

public enum NicntAuthSystem
{
    Auto,
    Ras3,
    Ras2
}

public partial class NicntGeneratorDialog : Window
{
    private static readonly Random _rng = new();

    private string? _detectedNkiPath;
    private string? _detectedKontaktVersion;
    private int _detectedMajorVersion = 0;
    private bool _regKeyCustomized = false;
    private bool _nicntFileNameCustomized = false;

    public string TargetDirectory => TxtTargetDir.Text.Trim();
    public string LibraryName => TxtLibName.Text.Trim();
    public string Company => string.IsNullOrWhiteSpace(TxtCompany.Text) ? "Custom Library" : TxtCompany.Text.Trim();
    public string Snpid => TxtSnpid.Text.Trim().ToUpperInvariant();
    public string RegKey => string.IsNullOrWhiteSpace(TxtRegKey.Text) ? LibraryName : TxtRegKey.Text.Trim();

    public NicntGeneratorDialog(string? initialDirectory = null)
    {
        InitializeComponent();

        RandomizeSnpid();

        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
        {
            TxtTargetDir.Text = initialDirectory;
            PopulateFromDirectory(initialDirectory);
        }
    }

    private void PopulateFromDirectory(string dir)
    {
        string rawName = Path.GetFileName(dir.TrimEnd('\\', '/'));
        // Clean " Library" at the end (case-insensitive)
        string cleanedName = Regex.Replace(rawName, @"\s*Library\s*$", "", RegexOptions.IgnoreCase).Trim();
        if (string.IsNullOrEmpty(cleanedName)) cleanedName = rawName;

        if (string.IsNullOrEmpty(TxtLibName.Text))
        {
            TxtLibName.Text = cleanedName;
        }

        if (!_regKeyCustomized)
        {
            TxtRegKey.Text = cleanedName;
        }

        if (!_nicntFileNameCustomized)
        {
            TxtNicntFileName.Text = cleanedName;
        }

        if (string.IsNullOrWhiteSpace(TxtSnpid.Text))
        {
            RandomizeSnpid();
        }
        else
        {
            UpdateSnpidStatus();
        }
        UpdateRegKeyStatus();

        ScanTargetDirectoryForNki(dir);
    }

    private void ScanTargetDirectoryForNki(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            SetScanStatus("Sélectionnez un dossier de bibliothèque existant.", isWarning: true);
            return;
        }

        try
        {
            string? nkiFile = Directory.EnumerateFiles(dir, "*.nki", SearchOption.AllDirectories).FirstOrDefault()
                              ?? Directory.EnumerateFiles(dir, "*.nkm", SearchOption.AllDirectories).FirstOrDefault();

            if (nkiFile != null)
            {
                _detectedNkiPath = nkiFile;
                var meta = NkiInspector.Inspect(nkiFile);
                if (meta.IsRecognized && !string.IsNullOrWhiteSpace(meta.Version))
                {
                    _detectedKontaktVersion = meta.Version;
                    string firstPart = meta.Version.Split('.')[0];
                    int.TryParse(firstPart, out _detectedMajorVersion);

                    string nkiFileName = Path.GetFileName(nkiFile);
                    if (_detectedMajorVersion >= 7)
                    {
                        SetScanStatus($"🔍 Instrument : {nkiFileName} (Kontakt {_detectedKontaktVersion}) ➔ Format RAS3 (Kontakt 7/8 NKS)", isSuccess: true);
                    }
                    else
                    {
                        SetScanStatus($"🔍 Instrument : {nkiFileName} (Kontakt {_detectedKontaktVersion}) ➔ Format RAS2 (Kontakt < 7 universel)", isSuccess: true);
                    }
                }
                else
                {
                    _detectedKontaktVersion = null;
                    _detectedMajorVersion = 0;
                    SetScanStatus($"🔍 Instrument : {Path.GetFileName(nkiFile)} (version inconnue) ➔ RAS2 par défaut", isWarning: false);
                }
            }
            else
            {
                _detectedNkiPath = null;
                _detectedKontaktVersion = null;
                _detectedMajorVersion = 0;
                SetScanStatus("Aucun instrument .nki/.nkm trouvé ➔ RAS2 par défaut (rack classique)", isWarning: false);
            }
        }
        catch (Exception ex)
        {
            SetScanStatus($"Scan instruments : {ex.Message}", isWarning: true);
        }
    }

    private void SetScanStatus(string message, bool isSuccess = false, bool isWarning = false)
    {
        if (TxtScanStatus == null || DotScanStatus == null) return;

        TxtScanStatus.Text = message;
        if (isSuccess)
        {
            DotScanStatus.Fill = TryFindResource("SuccessBrush") as Brush ?? Brushes.LightGreen;
            TxtScanStatus.Foreground = TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
        }
        else if (isWarning)
        {
            DotScanStatus.Fill = TryFindResource("WarningBrush") as Brush ?? Brushes.Orange;
            TxtScanStatus.Foreground = TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        }
        else
        {
            DotScanStatus.Fill = TryFindResource("AccentHoverBrush") as Brush ?? Brushes.DodgerBlue;
            TxtScanStatus.Foreground = TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        }
    }

    private void CmbAuthMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Re-evaluates on selection changed if needed
    }

    private NicntAuthSystem GetEffectiveAuthSystem()
    {
        var selectedItem = CmbAuthMode?.SelectedItem as ComboBoxItem;
        string tag = selectedItem?.Tag?.ToString() ?? "Auto";

        if (tag == "RAS3") return NicntAuthSystem.Ras3;
        if (tag == "RAS2") return NicntAuthSystem.Ras2;

        // Auto: version >= 7 means Kontakt 7/8 -> RAS3, otherwise RAS2
        return _detectedMajorVersion >= 7 ? NicntAuthSystem.Ras3 : NicntAuthSystem.Ras2;
    }

    private void RandomizeSnpid()
    {
        try
        {
            string available = SnpidCollisionService.Instance.GenerateAvailableSnpid();
            TxtSnpid.Text = available;
            UpdateSnpidStatus();
        }
        catch (InvalidOperationException ex)
        {
            TxtValidation.Text = ex.Message;
        }
    }

    private void RandomizeSnpid_Click(object sender, RoutedEventArgs e)
    {
        RandomizeSnpid();
    }

    private void TxtSnpid_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSnpidStatus();
    }

    private void UpdateSnpidStatus()
    {
        if (TxtSnpidStatus == null) return;

        string current = Snpid;
        if (string.IsNullOrWhiteSpace(current) || current.Length < 3)
        {
            TxtSnpidStatus.Text = LocalizationManager.GetString("Loc_Tool_NicntGen_SnpidHelp", "Unique 3-character hex/id");
            TxtSnpidStatus.Foreground = FindResource("TextMutedBrush") as Brush ?? Brushes.Gray;
            return;
        }

        if (SnpidCollisionService.Instance.IsSnpidTaken(current, out string? conflictingLibrary))
        {
            string template = LocalizationManager.GetString("Loc_Tool_NicntGen_SnpidCollision", "⚠ Already in use by: {0}");
            TxtSnpidStatus.Text = string.Format(template, conflictingLibrary);
            TxtSnpidStatus.Foreground = FindResource("ErrorBrush") as Brush ?? Brushes.Crimson;
        }
        else
        {
            TxtSnpidStatus.Text = LocalizationManager.GetString("Loc_Tool_NicntGen_SnpidAvailable", "✓ Available (no collision detected)");
            TxtSnpidStatus.Foreground = Brushes.MediumSeaGreen;
        }
    }

    private void BrowseTargetDir_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Target Library Root Folder"
        };
        if (!string.IsNullOrEmpty(TxtTargetDir.Text) && Directory.Exists(TxtTargetDir.Text))
        {
            dialog.InitialDirectory = TxtTargetDir.Text;
        }

        if (dialog.ShowDialog() == true)
        {
            TxtTargetDir.Text = dialog.FolderName;
            PopulateFromDirectory(dialog.FolderName);
        }
    }

    private void BrowseCustomImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Banner Image",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            TxtCustomImage.Text = dialog.FileName;
        }
    }

    private void TxtTargetDir_TextChanged(object sender, TextChangedEventArgs e)
    {
        string path = TxtTargetDir.Text.Trim();
        if (Directory.Exists(path) && string.IsNullOrEmpty(TxtLibName.Text))
        {
            string rawName = Path.GetFileName(path.TrimEnd('\\', '/'));
            string cleanedName = Regex.Replace(rawName, @"\s*Library\s*$", "", RegexOptions.IgnoreCase).Trim();
            if (string.IsNullOrEmpty(cleanedName)) cleanedName = rawName;

            TxtLibName.Text = cleanedName;
            if (!_regKeyCustomized)
            {
                TxtRegKey.Text = cleanedName;
            }
            if (!_nicntFileNameCustomized)
            {
                TxtNicntFileName.Text = cleanedName;
            }
            ScanTargetDirectoryForNki(path);
        }
    }

    private void TxtLibName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_regKeyCustomized)
        {
            TxtRegKey.Text = TxtLibName.Text.Trim();
        }

        if (!_nicntFileNameCustomized)
        {
            TxtNicntFileName.Text = TxtLibName.Text.Trim();
        }
        UpdateRegKeyStatus();
    }

    private void TxtRegKey_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TxtRegKey.IsFocused && TxtRegKey.Text != TxtLibName.Text)
        {
            _regKeyCustomized = true;
        }
        UpdateRegKeyStatus();
    }

    private void UpdateRegKeyStatus()
    {
        if (TxtRegKeyStatus == null) return;

        string key = RegKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            TxtRegKeyStatus.Visibility = Visibility.Collapsed;
            return;
        }

        if (SnpidCollisionService.Instance.IsRegKeyTaken(key, out string? conflictingLibrary))
        {
            string template = LocalizationManager.GetString("Loc_Tool_NicntGen_RegKeyCollision", "⚠ Existing registry key: {0}");
            TxtRegKeyStatus.Text = string.Format(template, conflictingLibrary);
            TxtRegKeyStatus.Foreground = Brushes.Orange;
            TxtRegKeyStatus.Visibility = Visibility.Visible;
        }
        else
        {
            TxtRegKeyStatus.Visibility = Visibility.Collapsed;
        }
    }

    private void TxtNicntFileName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TxtNicntFileName.IsFocused && TxtNicntFileName.Text != TxtLibName.Text)
        {
            _nicntFileNameCustomized = true;
        }
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TargetDirectory) || !Directory.Exists(TargetDirectory))
        {
            TxtValidation.Text = "Please specify an existing target library directory.";
            return;
        }

        if (string.IsNullOrWhiteSpace(LibraryName))
        {
            TxtValidation.Text = "Please enter a Library Name.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Snpid) || Snpid.Length < 3 || Snpid.Length > 4)
        {
            TxtValidation.Text = "SNPID must be 3 or 4 characters (e.g. U01, 879, A01).";
            return;
        }

        if (SnpidCollisionService.Instance.IsSnpidTaken(Snpid, out string? conflictingLibrary))
        {
            string btnText = LocalizationManager.GetString("Loc_Tool_NicntGen_SnpidBtn", "Generate Random");
            TxtValidation.Text = $"SNPID '{Snpid}' is already used by '{conflictingLibrary}'. Please click '{btnText}' or choose another SNPID.";
            return;
        }

        string rawNicntName = TxtNicntFileName.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawNicntName))
        {
            rawNicntName = LibraryName;
        }
        if (rawNicntName.EndsWith(".nicnt", StringComparison.OrdinalIgnoreCase))
        {
            rawNicntName = rawNicntName.Substring(0, rawNicntName.Length - ".nicnt".Length).Trim();
        }
        string finalNicntFileName = $"{rawNicntName}.nicnt";

        string stagingDir = Path.Combine(Path.GetTempPath(), $"nicnt_staging_{Guid.NewGuid():N}");
        try
        {
            string stagingResDir = Path.Combine(stagingDir, "Resources");
            Directory.CreateDirectory(stagingResDir);

            string libBrowserStagingPath = Path.Combine(stagingResDir, ".LibBrowser.png");
            string wallpaperPath = Path.Combine(TargetDirectory, "wallpaper.png");

            bool useCustomImage = RbCustomWallpaper.IsChecked == true &&
                                  !string.IsNullOrWhiteSpace(TxtCustomImage.Text) &&
                                  File.Exists(TxtCustomImage.Text);

            if (useCustomImage)
            {
                SaveCustomImageAsPng(TxtCustomImage.Text, wallpaperPath, 800, 200);
                SaveCustomImageAsPng(TxtCustomImage.Text, libBrowserStagingPath, 522, 98);
            }
            else
            {
                GenerateMinimalistWallpaper(wallpaperPath, LibraryName, Company, 800, 200);
                GenerateMinimalistWallpaper(libBrowserStagingPath, LibraryName, Company, 522, 98);
            }

            // 1. Generate XML Content matching effective AuthSystem (RAS3 if Kontakt >= 7, RAS2 otherwise)
            var authSystem = GetEffectiveAuthSystem();
            string nicntContent = authSystem == NicntAuthSystem.Ras3
                ? GenerateNicntXmlRas3(LibraryName, Company, Snpid, RegKey)
                : GenerateNicntXmlRas2(LibraryName, Company, Snpid, RegKey);

            // 2. Pack authentic monolithic NI FC MTD/TOC container
            string nicntPath = Path.Combine(TargetDirectory, finalNicntFileName);

            await NicntArchiveWriter.PackAsync(
                nicntPath,
                nicntContent,
                version: authSystem == NicntAuthSystem.Ras3 ? "1.1.0" : "1.0",
                resourcesDirectory: stagingResDir);

            string profileLabel = authSystem == NicntAuthSystem.Ras3
                ? "RAS3 (Kontakt 7/8 NKS - spec 1.0.16)"
                : "RAS2 (Kontakt < 7 Rack classique - spec 1.0.9)";

            MessageBox.Show(
                this,
                $"Successfully generated authentic NICNT container:\n• {nicntPath} (NI FC MTD/TOC monolith)\n• {wallpaperPath}\n• Embedded Resource: .LibBrowser.png\n\nProfile: {profileLabel}\nSNPID: {Snpid}\nRegKey: {RegKey}",
                "NICNT Monolith Generated",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            TxtValidation.Text = $"Generation failed: {ex.Message}";
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, true);
            }
            catch
            {
                // Ignore temp directory deletion errors
            }
        }
    }

    private static string GenerateNicntXmlRas3(string libName, string company, string snpid, string regKey)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\" ?>");
        sb.AppendLine("<ProductHints spec=\"1.0.16\">");
        sb.AppendLine();
        sb.AppendLine("  <Product version=\"2\">");
        sb.AppendLine($"    <UPID>{Guid.NewGuid()}</UPID>");
        sb.AppendLine($"    <Name>{EscapeXml(libName)}</Name>");
        sb.AppendLine("    <Type>Content</Type>");
        sb.AppendLine("    <NKSEnabled>true</NKSEnabled>");
        sb.AppendLine("    <Relevance>");
        sb.AppendLine("      <Application minVersion=\"7.0.0.0\" nativeContent=\"true\">kontakt</Application>");
        sb.AppendLine("    </Relevance>");
        sb.AppendLine("    <PoweredBy>Kontakt</PoweredBy>");
        sb.AppendLine("    <Visibility target=\"Standalone\">7</Visibility>");
        sb.AppendLine($"    <Company>{EscapeXml(company)}</Company>");
        sb.AppendLine("    <AuthSystem>RAS3</AuthSystem>");
        sb.AppendLine($"    <SNPID>{EscapeXml(snpid)}</SNPID>");
        sb.AppendLine($"    <RegKey>{EscapeXml(regKey)}</RegKey>");
        sb.AppendLine("    <ProductSpecific>");
        sb.AppendLine("      <Visibility type=\"Number\">3</Visibility>");
        sb.AppendLine("    </ProductSpecific>");
        sb.AppendLine("  </Product>");
        sb.AppendLine();
        sb.AppendLine("</ProductHints>");
        return sb.ToString();
    }

    private static string GenerateNicntXmlRas2(string libName, string company, string snpid, string regKey)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\" ?>");
        sb.AppendLine("<ProductHints spec=\"1.0.9\">");
        sb.AppendLine();
        sb.AppendLine("  <Product version=\"1\">");
        sb.AppendLine($"    <Company>{EscapeXml(company)}</Company>");
        sb.AppendLine($"    <Name>{EscapeXml(libName)}</Name>");
        sb.AppendLine($"    <RegKey>{EscapeXml(regKey)}</RegKey>");
        sb.AppendLine("    <Type>Content</Type>");
        sb.AppendLine("    <PoweredBy>Kontakt</PoweredBy>");
        sb.AppendLine("    <Icon>kontakt</Icon>");
        sb.AppendLine("    <Visibility>1</Visibility>");
        sb.AppendLine("    <AuthSystem>RAS2</AuthSystem>");
        sb.AppendLine($"    <SNPID>{EscapeXml(snpid)}</SNPID>");
        sb.AppendLine("    <ProductSpecific>");
        sb.AppendLine("      <Visibility type=\"Number\">3</Visibility>");
        sb.AppendLine("    </ProductSpecific>");
        sb.AppendLine("  </Product>");
        sb.AppendLine();
        sb.AppendLine("</ProductHints>");
        return sb.ToString();
    }

    private static string EscapeXml(string input)
    {
        return input.Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;")
                    .Replace("\"", "&quot;")
                    .Replace("'", "&apos;");
    }

    private static void SaveCustomImageAsPng(string sourcePath, string destPath, int targetWidth, int targetHeight)
    {
        var srcUri = new Uri(sourcePath, UriKind.Absolute);
        var bitmap = new BitmapImage(srcUri);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(bitmap, new Rect(0, 0, targetWidth, targetHeight));
        }

        var rtb = new RenderTargetBitmap(targetWidth, targetHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    private static void GenerateMinimalistWallpaper(string outputPath, string libraryName, string company, int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var gradient = new LinearGradientBrush(
                Color.FromRgb(0x15, 0x16, 0x1C),
                Color.FromRgb(0x22, 0x24, 0x30),
                new Point(0, 0),
                new Point(1, 1));
            dc.DrawRectangle(gradient, null, new Rect(0, 0, width, height));

            var accentPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x24)), 2.5);
            dc.DrawLine(accentPen, new Point(0, 1.25), new Point(width, 1.25));

            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0x30, 0x3E)), 1.0);
            dc.DrawLine(borderPen, new Point(0, height - 1), new Point(width, height - 1));

            double scale = height / 200.0;
            double titleSize = Math.Max(16, 26 * scale);
            double subSize = Math.Max(10, 12 * scale);

            if (width >= 400 && height >= 70)
            {
                double badgeW = 90 * scale;
                double badgeH = 22 * scale;
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                    null,
                    new Rect(width - badgeW - (15 * scale), 12 * scale, badgeW, badgeH),
                    3, 3);

                var typeFont = new FormattedText(
                    "KONTAKT",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    Math.Max(8, 10 * scale),
                    new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x24)),
                    1.0);
                dc.DrawText(typeFont, new Point(width - badgeW - (15 * scale) + (14 * scale), 15 * scale));
            }

            var titleFont = new FormattedText(
                libraryName,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                titleSize,
                Brushes.White,
                1.0);
            dc.DrawText(titleFont, new Point(25 * scale, 25 * scale));

            var companyFont = new FormattedText(
                company.ToUpperInvariant(),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                subSize,
                new SolidColorBrush(Color.FromRgb(0x9A, 0x9B, 0xAA)),
                1.0);
            dc.DrawText(companyFont, new Point(26 * scale, (25 * scale) + titleSize + 6));
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
