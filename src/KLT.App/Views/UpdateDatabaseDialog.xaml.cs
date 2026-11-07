namespace KLT.App.Views;

using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NKXTool.Core.Cryptography;

public enum KeyDatabaseUpdateSource
{
    Online,
    LocalNativeAccess,
    CustomXml
}

public partial class UpdateDatabaseDialog : Window
{
    public KeyDatabaseUpdateSource SelectedSource { get; private set; } = KeyDatabaseUpdateSource.Online;
    public string? SelectedXmlPath { get; private set; }

    private readonly string _defaultLocalXml;
    private readonly bool _localXmlExists;

    public UpdateDatabaseDialog()
    {
        InitializeComponent();

        _defaultLocalXml = NkxKeyDatabase.ResolveDefaultNativeAccessXmlPath();
        _localXmlExists = File.Exists(_defaultLocalXml);

        TxtLocalPath.Text = _defaultLocalXml;

        if (_localXmlExists)
        {
            TxtLocalStatus.Text = Application.Current?.TryFindResource("Loc_UpdateDb_OptLocal_Detected") as string ?? "File detected";
            TxtLocalStatus.Foreground = TryFindResource("SuccessBrush") as Brush ?? Brushes.LightGreen;
        }
        else
        {
            TxtLocalStatus.Text = Application.Current?.TryFindResource("Loc_UpdateDb_OptLocal_NotFound") as string ?? "Not detected on this system";
            TxtLocalStatus.Foreground = TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray;
        }

        UpdateVisualSelection();
    }

    private void Option_Checked(object sender, RoutedEventArgs e)
    {
        UpdateVisualSelection();
    }

    private void CardOnline_MouseDown(object sender, MouseButtonEventArgs e)
    {
        RbOnline.IsChecked = true;
    }

    private void CardLocal_MouseDown(object sender, MouseButtonEventArgs e)
    {
        RbLocal.IsChecked = true;
    }

    private void CardCustom_MouseDown(object sender, MouseButtonEventArgs e)
    {
        RbCustom.IsChecked = true;
    }

    private void TxtCustomPath_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(TxtCustomPath.Text) && RbCustom.IsChecked != true)
        {
            RbCustom.IsChecked = true;
        }
        TxtValidationError.Text = string.Empty;
    }

    private void BtnBrowseCustom_Click(object sender, RoutedEventArgs e)
    {
        RbCustom.IsChecked = true;
        var dialog = new OpenFileDialog
        {
            Title = "Select NativeAccess.xml or ProductHints XML",
            Filter = "XML files (*.xml)|*.xml|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            TxtCustomPath.Text = dialog.FileName;
        }
    }

    private void UpdateVisualSelection()
    {
        if (CardOnline == null || CardLocal == null || CardCustom == null)
            return;

        var accentBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
        var borderBrush = TryFindResource("BorderBrush") as Brush ?? Brushes.DimGray;

        CardOnline.BorderBrush = RbOnline.IsChecked == true ? accentBrush : borderBrush;
        CardLocal.BorderBrush = RbLocal.IsChecked == true ? accentBrush : borderBrush;
        CardCustom.BorderBrush = RbCustom.IsChecked == true ? accentBrush : borderBrush;
    }

    private void BtnUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (RbOnline.IsChecked == true)
        {
            SelectedSource = KeyDatabaseUpdateSource.Online;
            SelectedXmlPath = null;
        }
        else if (RbLocal.IsChecked == true)
        {
            if (!_localXmlExists)
            {
                TxtValidationError.Text = Application.Current?.TryFindResource("Loc_UpdateDb_OptLocal_NotFound") as string ?? "Local NativeAccess.xml not found on this machine.";
                return;
            }
            SelectedSource = KeyDatabaseUpdateSource.LocalNativeAccess;
            SelectedXmlPath = _defaultLocalXml;
        }
        else if (RbCustom.IsChecked == true)
        {
            string path = TxtCustomPath.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                TxtValidationError.Text = Application.Current?.TryFindResource("Loc_UpdateDb_ErrSelectXml") as string ?? "Please select an existing XML file.";
                TxtCustomPath.Focus();
                return;
            }
            SelectedSource = KeyDatabaseUpdateSource.CustomXml;
            SelectedXmlPath = Path.GetFullPath(path);
        }

        DialogResult = true;
        Close();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
