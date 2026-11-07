namespace KLT.App.Views;

using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using KLT.App.Localization;
using KLT.Application.Conversion;

public partial class ConversionSummaryDialog : Window
{
    private readonly string _destinationFolder;

    public ICommand OpenDestinationCommand { get; }
    public ICommand CloseCommand { get; }

    public ConversionSummaryDialog(string libraryName, string sourcePath, string destinationPath, LibraryConversionResult result)
    {
        InitializeComponent();

        _destinationFolder = destinationPath;

        TxtLibraryName.Text = libraryName;
        TxtDestinationFolder.Text = destinationPath;

        TxtOriginalSize.Text = FormatBytes(result.SourceTotalBytes);
        TxtConvertedSize.Text = FormatBytes(result.DestinationTotalBytes);

        if (result.SourceTotalBytes > 0 && result.DestinationTotalBytes > 0 && result.SourceTotalBytes >= result.DestinationTotalBytes)
        {
            long diffBytes = result.SourceTotalBytes - result.DestinationTotalBytes;
            TxtSpaceSaved.Text = $"-{result.SizeSavingsPercent:F1}%";
            TxtSpaceSavedBytes.Text = $"-{FormatBytes(diffBytes)}";
        }
        else
        {
            TxtSpaceSaved.Text = "0%";
            TxtSpaceSavedBytes.Text = "0 B";
        }

        TxtTimeElapsed.Text = string.Format("{0:D2}:{1:D2}:{2:D2}",
            (int)result.Elapsed.TotalHours,
            result.Elapsed.Minutes,
            result.Elapsed.Seconds);

        string monolithsFmt = LocalizationManager.GetString("Loc_Summary_MonolithsCount", "{0} monolith archive(s)");
        TxtMonoliths.Text = string.Format(monolithsFmt, result.MonolithsProcessed);

        string samplesFmt = LocalizationManager.GetString("Loc_Summary_SamplesCount", "{0} samples converted ({1} preserved)");
        TxtSamples.Text = string.Format(samplesFmt, result.AudioSamplesConverted, result.AudioSamplesPreserved);

        string dummiesFmt = LocalizationManager.GetString("Loc_Summary_DummiesCount", "{0} silent NCW dummy placeholder(s)");
        TxtDummies.Text = string.Format(dummiesFmt, result.DummiesInserted);

        OpenDestinationCommand = new RelayCommand(OpenDestination);
        CloseCommand = new RelayCommand(() => Close());
    }

    private void OpenDestination()
    {
        try
        {
            if (Directory.Exists(_destinationFolder))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _destinationFolder,
                    UseShellExecute = true
                });
            }
        }
        catch { }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number /= 1024;
            counter++;
            if (counter >= suffixes.Length - 1) break;
        }
        return $"{number:F1} {suffixes[counter]}";
    }
}
